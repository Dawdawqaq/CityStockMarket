using System;
using System.Collections.Generic;
using System.Linq;

namespace CityStockMarket
{
    public sealed partial class StockMarketSystem
    {
        private readonly Dictionary<string, (int Month, long Order)> ipoArrival = new Dictionary<string, (int, long)>(StringComparer.Ordinal);
        private long ipoArrivalOrder;

        private void ObserveIpoCandidates(int month)
        {
            // 候选时间只反映当前会话内首次满足门槛的采样，落选后重新达标时重新入队。
            foreach (string id in ipoArrival.Keys.ToArray())
                if (!candidates.TryGetValue(id, out var candidate) || delistingSave.Suspended.ContainsKey(id) || !MeetsIpoThreshold(candidate))
                    ipoArrival.Remove(id);
            long order = ++ipoArrivalOrder;
            foreach (var pair in candidates)
                if (!ipoArrival.ContainsKey(pair.Key) && !delistingSave.Suspended.ContainsKey(pair.Key) && MeetsIpoThreshold(pair.Value))
                    ipoArrival.Add(pair.Key, (month, order));
        }

        private Listing AdmitBrand(string id, MarketCandidate candidate, int? issuePrice = null)
        {
            var listing = new Listing { Id = id, Name = id };
            UpdateListing(listing, candidate, issuePrice);
            Book.AssignTicker(listing);
            Book.Listings.Add(listing);
            listedById.Add(id, listing);
            candidates.Remove(id);
            ipoArrival.Remove(id);
            return listing;
        }

        internal object ReadIpoQueue()
        {
            bool manual = Settings.ApprovalMode == IpoApprovalMode.Manual;
            int openSlots = ManualIpoSeats(out int[] sectorCounts);
            return new
            {
                manual,
                sampled = HasIndustrySample,
                openSlots,
                rows = candidates.Where(pair => !delistingSave.Suspended.ContainsKey(pair.Key) && MeetsIpoThreshold(pair.Value))
                    .OrderByDescending(pair => pair.Value.Statistics.Workers).ThenBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => ReadIpoCandidate(pair, sectorCounts))
            };
        }

        private object ReadIpoCandidate(KeyValuePair<string, MarketCandidate> pair, int[] sectorCounts)
        {
            MarketCandidate candidate = pair.Value;
            var estimate = EstimateListing(candidate.Statistics);
            int suggested = estimate?.FairPrice ?? 0;
            var range = suggested > 0 ? MarketAdmission.IssuePriceBand(suggested) : (Minimum: 0, Maximum: 0);
            ipoArrival.TryGetValue(pair.Key, out var arrival);
            return new
            {
                candidateMonth = arrival.Month, candidateOrder = arrival.Order,
                id = pair.Key, name = GetBrandDisplayName(candidate.Brand, pair.Key),
                sector = (int)candidate.Sector, product = candidate.Product, workers = candidate.Statistics.Workers,
                locations = candidate.Statistics.Locations, capacity = candidate.Statistics.Capacity, margin = estimate?.Margin,
                suggested, minimum = range.Minimum, maximum = range.Maximum,
                sectorFull = IpoSectorFull(candidate.Sector, sectorCounts)
            };
        }

        internal string ApproveIpo(string id, int expectedSuggestion, int price, string requestedAlias = "")
        {
            if (Settings.ApprovalMode != IpoApprovalMode.Manual)
                return MarketText.Get("手动 IPO 审批当前未启用。", "Manual IPO approval is currently disabled.");
            if (string.IsNullOrEmpty(id) || delistingSave.Suspended.ContainsKey(id) || listedById.ContainsKey(id) || !candidates.TryGetValue(id, out var candidate) || !MeetsIpoThreshold(candidate))
                return MarketText.Get("该品牌已上市或已不符合上市门槛。", "The brand is already listed or no longer qualifies.");
            if (ManualIpoSeats(out int[] sectorCounts) <= 0)
                return MarketText.Get("交易所已无可用上市席位。", "The exchange has no open listing seats.");
            if (IpoSectorFull(candidate.Sector, sectorCounts))
                return MarketText.Get("该板块的上市配额已满。", "This sector has reached its listing quota.");

            int suggested = EstimateListing(candidate.Statistics)?.FairPrice ?? 0;
            if (suggested == 0)
                return MarketText.Get("等待该品牌的有效利润样本。", "Waiting for a valid profit sample for this brand.");
            if (suggested != expectedSuggestion)
                return MarketText.Get("建议发行价已更新，请核对后再批准。", "The suggested price changed. Review it before approving.");
            var range = MarketAdmission.IssuePriceBand(suggested);
            if (price < range.Minimum || price > range.Maximum)
                return MarketText.Get("发行价超出允许区间。", "The issue price is outside the allowed range.");

            if (!MarketBook.TryNormalizeAlias(requestedAlias, out string alias))
                return MarketText.Get("上市名称过长或包含无效字符。", "The listing name is too long or contains invalid characters.");

            Listing listing = AdmitBrand(id, candidate, price);
            listing.Alias = alias;
            GetIndustry(listing.Sector, SectorTotal).ListedBrands++;
            GetIndustry(listing.Sector, listing.Product).ListedBrands++;
            News.PublishEvent("ipo", listing.Id,
                MarketText.Get($"【新股鸣锣】{listing.DisplayName} 获准挂牌，正式开启二级市场交易（代码 {listing.Ticker}）",
                    $"IPO bell · {listing.DisplayName} cleared listing approval and began trading (ticker {listing.Ticker})."), 90, true);
            IndustryRevision++;
            Revision++;
            return MarketText.Get($"已批准 {listing.DisplayName} 上市，发行价 ₡{price / 100m:N2}。",
                $"{listing.DisplayName} was listed at an issue price of ₡{price / 100m:N2}.");
        }

        private int ManualIpoSeats(out int[] sectorCounts)
        {
            sectorCounts = new int[5];
            int occupied = 0;
            foreach (Listing listing in Book.Listings)
            {
                if (listing.ExemptFromActiveSlots) continue;
                sectorCounts[(int)listing.Sector]++;
                occupied++;
            }
            return MarketAdmission.OpenSlots(Settings.Admission.Capacity, occupied, Book.Listings.Count);
        }

        private bool IpoSectorFull(Sector sector, int[] counts) => Settings.Admission.Mode == SelectionMode.Balanced &&
            counts[(int)sector] >= MarketAdmission.Quotas(Settings.Admission.Capacity)[(int)sector];

        private bool CanLocateBranch(string id) => listedById.ContainsKey(id) ||
            (!delistingSave.Suspended.ContainsKey(id) && candidates.TryGetValue(id, out var candidate) && MeetsIpoThreshold(candidate));

        private bool MeetsIpoThreshold(MarketCandidate candidate) => candidate.Sector != Sector.Storage &&
            MarketAdmission.IsEligible(Settings.Admission.Threshold, candidate.Statistics.Workers, candidate.Statistics.Locations);
    }
}
