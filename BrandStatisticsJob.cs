using System;
using Game.Agents;
using Game.Buildings;
using Game.Common;
using Game.Companies;
using Game.Economy;
using Game.Events;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;

namespace CityStockMarket
{
    internal readonly struct BrandIndustryKey : IEquatable<BrandIndustryKey>
    {
        internal readonly Entity Brand;
        internal readonly Sector Sector;
        internal readonly Resource Product;

        internal BrandIndustryKey(Entity brand, Sector sector, Resource product)
        {
            Brand = brand;
            Sector = sector;
            Product = product;
        }

        public bool Equals(BrandIndustryKey other) => Brand == other.Brand && Sector == other.Sector && Product == other.Product;

        public override int GetHashCode()
        {
            ulong product = (ulong)Product;
            return unchecked((Brand.GetHashCode() * 397 ^ (int)Sector) * 397 ^ (int)(product ^ (product >> 32)));
        }
    }

    internal struct BrandStatistics
    {
        internal int Locations;
        internal int Workers;
        internal int Capacity;
        internal long Profit;
        internal long Income;
        internal int ReportingLocations;
        internal long TaxRateTotal;
        internal int BurningLocations;
        internal int PowerOutLocations;
        internal int WaterOutLocations;
        internal int HighEdShortageLocations;
        internal int MaterialShortageLocations;
        internal int LowCustomerLocations;
        internal int TelecomIssueLocations;
        internal int GarbageIssueLocations;
        internal int MailIssueLocations;
        internal int SickStaffLocations;
        internal int LowMoraleLocations;
    }

    internal readonly struct BranchKey : IEquatable<BranchKey>
    {
        internal readonly Entity Brand;
        internal readonly Entity Building;

        internal BranchKey(Entity brand, Entity building)
        {
            Brand = brand;
            Building = building;
        }

        public bool Equals(BranchKey other) => Brand == other.Brand && Building == other.Building;
        public override int GetHashCode() => unchecked(Brand.GetHashCode() * 397 ^ Building.GetHashCode());
    }

    internal struct BranchSize
    {
        internal int Workers;
        internal int Capacity;
    }

    [BurstCompile]
    internal struct BrandStatisticsJob : IJobChunk
    {
        [ReadOnly] internal ComponentTypeHandle<CompanyData> Companies;
        [ReadOnly] internal ComponentTypeHandle<PropertyRenter> Renters;
        [ReadOnly] internal ComponentTypeHandle<WorkProvider> WorkProviders;
        [ReadOnly] internal ComponentTypeHandle<CompanyStatisticData> Statistics;
        [ReadOnly] internal ComponentTypeHandle<CompanyNotifications> CompanyAlerts;
        [ReadOnly] internal BufferTypeHandle<Employee> Employees;
        [ReadOnly] internal ComponentTypeHandle<CommercialCompany> Commercial;
        [ReadOnly] internal ComponentTypeHandle<OfficeCompany> Office;
        [ReadOnly] internal ComponentTypeHandle<Game.Companies.ExtractorCompany> Extractor;
        [ReadOnly] internal ComponentTypeHandle<Game.Companies.StorageCompany> Storage;
        [ReadOnly] internal ComponentTypeHandle<PrefabRef> Prefabs;
        [ReadOnly] internal ComponentLookup<IndustrialProcessData> Processes;
        [ReadOnly] internal ComponentLookup<Building> Buildings;
        [ReadOnly] internal ComponentLookup<Deleted> DeletedBuildings;
        [ReadOnly] internal ComponentLookup<Temp> TemporaryBuildings;
        [ReadOnly] internal ComponentLookup<Abandoned> AbandonedBuildings;
        [ReadOnly] internal ComponentLookup<Destroyed> DestroyedBuildings;
        [ReadOnly] internal ComponentLookup<OnFire> Fires;
        [ReadOnly] internal ComponentLookup<ElectricityConsumer> Electricity;
        [ReadOnly] internal ComponentLookup<WaterConsumer> Water;
        [ReadOnly] internal BufferLookup<Efficiency> Efficiencies;
        [ReadOnly] internal NativeArray<int> TaxRates;
        internal NativeParallelHashSet<Entity> ActiveBrands;
        internal NativeParallelHashMap<Entity, BrandStatistics> Brands;
        internal NativeParallelHashMap<BrandIndustryKey, IndustryActivity> Industries;
        internal NativeParallelHashMap<BranchKey, BranchSize> Branches;

        public void Execute(in ArchetypeChunk chunk, int chunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
        {
            var companies = chunk.GetNativeArray(ref Companies);
            var renters = chunk.GetNativeArray(ref Renters);
            var workplaces = chunk.GetNativeArray(ref WorkProviders);
            var employees = chunk.GetBufferAccessor(ref Employees);
            var statistics = chunk.GetNativeArray(ref Statistics);
            var companyAlerts = chunk.GetNativeArray(ref CompanyAlerts);
            var prefabRefs = chunk.GetNativeArray(ref Prefabs);
            bool isStorage = chunk.Has(ref Storage);
            bool isExtractor = chunk.Has(ref Extractor);
            Sector sector = isStorage ? Sector.Storage : chunk.Has(ref Office) ? Sector.Office : chunk.Has(ref Commercial) ? Sector.Retail
                : isExtractor ? Sector.Extraction : Sector.Manufacturing;

            var enumerator = new ChunkEntityEnumerator(useEnabledMask, chunkEnabledMask, chunk.Count);
            while (enumerator.NextEntityIndex(out int index))
            {
                Entity brand = companies[index].m_Brand;
                if (brand == Entity.Null) continue;

                // 正在换址或缺少经营缓冲的企业也能阻止品牌退市。
                ActiveBrands.Add(brand);
                Entity property = renters[index].m_Property;
                // 拆除后企业可能仍保留租赁引用，经营统计只计有效建筑。
                if (property == Entity.Null || !Buildings.HasComponent(property) || DeletedBuildings.HasComponent(property) ||
                    TemporaryBuildings.HasComponent(property) || AbandonedBuildings.HasComponent(property) || DestroyedBuildings.HasComponent(property))
                    continue;

                Resource resource = Processes.TryGetComponent(prefabRefs[index].m_Prefab, out var process)
                    ? process.m_Output.m_Resource
                    : Resource.NoResource;
                Sector locationSector = !isStorage && isExtractor && resource == Resource.Fish ? Sector.Fishing : sector;
                int workers = employees.Length > 0 ? employees[index].Length : 0;

                // 同一品牌可能经营多种产品，按营业点分别汇总原版的产出分类。
                var industry = new BrandIndustryKey(brand, locationSector, resource);
                Industries.TryGetValue(industry, out IndustryActivity activity);
                activity.Locations++;
                activity.Workers += workers;
                Industries[industry] = activity;

                // 仓储只进入行业概览，原有估值仍计算生产及商业营业点。
                if (isStorage || !workplaces.IsCreated || employees.Length == 0)
                    continue;

                // 同一品牌在同一栋楼里的营业点合并，定位时只访问该楼一次。
                var branch = new BranchKey(brand, property);
                Branches.TryGetValue(branch, out BranchSize size);
                size.Workers += workers;
                size.Capacity += workplaces[index].m_MaxWorkers;
                Branches[branch] = size;

                Brands.TryGetValue(brand, out var aggregate);
                aggregate.Locations++;
                aggregate.Workers += workers;
                aggregate.Capacity += workplaces[index].m_MaxWorkers;
                aggregate.TaxRateTotal += GetTaxRate(locationSector, resource);
                if (Fires.HasComponent(property))
                    aggregate.BurningLocations++;
                if (Electricity.TryGetComponent(property, out var elec) && elec.m_WantedConsumption > 0 &&
                    (elec.m_Flags & (ElectricityConsumerFlags.NoElectricityWarning | ElectricityConsumerFlags.BottleneckWarning)) != 0)
                    aggregate.PowerOutLocations++;
                if (Water.TryGetComponent(property, out var water) && water.m_WantedConsumption > 0 &&
                    (!water.waterConnected || !water.sewageConnected ||
                     (water.m_FulfilledFresh < water.m_WantedConsumption && water.m_FreshCooldownCounter >= 4) ||
                     (water.m_FulfilledSewage < water.m_WantedConsumption && water.m_SewageCooldownCounter >= 4)))
                    aggregate.WaterOutLocations++;
                if (workplaces[index].m_EducatedNotificationEntity != Entity.Null)
                    aggregate.HighEdShortageLocations++;
                bool hasMaterialShortage = companyAlerts.IsCreated && companyAlerts[index].m_NoInputEntity != Entity.Null;
                if (companyAlerts.IsCreated && companyAlerts[index].m_NoCustomersEntity != Entity.Null)
                    aggregate.LowCustomerLocations++;
                if (Efficiencies.TryGetBuffer(property, out var effBuffer))
                {
                    bool hasTelecom = false, hasGarbage = false, hasMail = false, hasSick = false, hasMorale = false;
                    for (int e = 0; e < effBuffer.Length; e++)
                    {
                        Efficiency item = effBuffer[e];
                        switch (item.m_Factor)
                        {
                            case EfficiencyFactor.MaterialSupply:
                            case EfficiencyFactor.LackResources:
                                if (item.m_Efficiency < 0.95f) hasMaterialShortage = true;
                                break;
                            case EfficiencyFactor.Telecom:
                                if (item.m_Efficiency < 0.95f) hasTelecom = true;
                                break;
                            case EfficiencyFactor.Garbage:
                                if (item.m_Efficiency < 0.95f) hasGarbage = true;
                                break;
                            case EfficiencyFactor.Mail:
                                if (item.m_Efficiency < 0.95f) hasMail = true;
                                break;
                            case EfficiencyFactor.SickEmployees:
                                if (item.m_Efficiency < 0.92f) hasSick = true;
                                break;
                            case EfficiencyFactor.EmployeeHappiness:
                                if (item.m_Efficiency < 0.92f) hasMorale = true;
                                break;
                        }
                    }
                    if (hasTelecom) aggregate.TelecomIssueLocations++;
                    if (hasGarbage) aggregate.GarbageIssueLocations++;
                    if (hasMail) aggregate.MailIssueLocations++;
                    if (hasSick) aggregate.SickStaffLocations++;
                    if (hasMorale) aggregate.LowMoraleLocations++;
                }
                if (hasMaterialShortage)
                    aggregate.MaterialShortageLocations++;
                if (statistics.IsCreated && statistics[index].m_Income > 0)
                {
                    aggregate.Income += statistics[index].m_Income;
                    aggregate.Profit += statistics[index].m_Profit;
                    aggregate.ReportingLocations++;
                }
                Brands[brand] = aggregate;
            }
        }

        private int GetTaxRate(Sector sector, Resource resource)
        {
            if (resource == Resource.NoResource)
            {
                TaxAreaType area = sector == Sector.Office ? TaxAreaType.Office
                    : sector == Sector.Retail ? TaxAreaType.Commercial : TaxAreaType.Industrial;
                return TaxSystem.GetTaxRate(area, TaxRates);
            }

            switch (sector)
            {
                case Sector.Office: return TaxSystem.GetOfficeTaxRate(resource, TaxRates);
                case Sector.Retail: return TaxSystem.GetCommercialTaxRate(resource, TaxRates);
                default: return TaxSystem.GetIndustrialTaxRate(resource, TaxRates);
            }
        }
    }
}
