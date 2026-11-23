using System;
using System.Collections.Generic;
using Game.Economy;

namespace CityStockMarket
{
    internal static class IndustryCatalog
    {
        private static readonly Sector[] ProductionPriority = { Sector.Manufacturing, Sector.Office, Sector.Extraction, Sector.Fishing, Sector.Retail };

        // 以原版公司模板的产出及仓储模板的存储资源去重。
        internal static readonly IReadOnlyDictionary<Sector, Resource[]> Products = new Dictionary<Sector, Resource[]>
        {
            [Sector.Manufacturing] = new[] { Resource.Beverages, Resource.Chemicals, Resource.Concrete, Resource.ConvenienceFood,
                Resource.Electronics, Resource.Food, Resource.Furniture, Resource.Machinery, Resource.Metals, Resource.Minerals,
                Resource.Paper, Resource.Petrochemicals, Resource.Pharmaceuticals, Resource.Plastics, Resource.Steel, Resource.Textiles,
                Resource.Timber, Resource.Vehicles },
            [Sector.Retail] = new[] { Resource.Beverages, Resource.Chemicals, Resource.ConvenienceFood, Resource.Electronics,
                Resource.Entertainment, Resource.Food, Resource.Furniture, Resource.Lodging, Resource.Meals, Resource.Paper,
                Resource.Petrochemicals, Resource.Pharmaceuticals, Resource.Plastics, Resource.Recreation, Resource.Textiles, Resource.Vehicles },
            [Sector.Office] = new[] { Resource.Financial, Resource.Software, Resource.Telecom, Resource.Media },
            [Sector.Extraction] = new[] { Resource.Coal, Resource.Cotton, Resource.Grain, Resource.Livestock, Resource.Oil,
                Resource.Ore, Resource.Stone, Resource.Vegetables, Resource.Wood },
            [Sector.Fishing] = new[] { Resource.Fish },
            [Sector.Storage] = new[] { Resource.Fish, Resource.Beverages, Resource.Chemicals, Resource.Coal, Resource.Concrete,
                Resource.ConvenienceFood, Resource.Cotton, Resource.Electronics, Resource.Food, Resource.Furniture, Resource.Grain,
                Resource.Livestock, Resource.Machinery, Resource.Metals, Resource.Minerals, Resource.Oil, Resource.Ore, Resource.Paper,
                Resource.Petrochemicals, Resource.Pharmaceuticals, Resource.Plastics, Resource.Steel, Resource.Stone, Resource.Textiles,
                Resource.Timber, Resource.Vegetables, Resource.Vehicles, Resource.Wood }
        };

        internal static Sector? ProductionSector(Resource resource)
        {
            foreach (Sector sector in ProductionPriority)
                if (Array.IndexOf(Products[sector], resource) >= 0) return sector;
            return null;
        }
    }
}
