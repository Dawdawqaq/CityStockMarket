using System.Linq;

namespace CityStockMarket
{
    public sealed partial class StockMarketSystem
    {
        internal string LiquidateHalted(string id, int shares, int quotedPrice, MarketRules rules)
        {
            if (listedById.TryGetValue(id, out Listing riskListing) && HasRiskPosition(riskListing))
                return MarketText.Get("请先在「持仓」页结清融资或做空仓位。", "Close the margin or short position on the Portfolio tab first.");
            string receipt = Book.LiquidateHalted(id, shares, quotedPrice, rules.RecoveryPercent, rules.CommissionBps, out Listing listing);
            if (listing == null) return receipt;

            PublishRemoval(listing);
            return receipt;
        }

        internal object ReadSuspendedBrands() => delistingSave.Suspended.Select(entry => new { id = entry.Key, name = entry.Value });

        internal string ManageListing(string id, int ticker, bool restore)
        {
            if (string.IsNullOrEmpty(id))
                return MarketText.Get("找不到这家企业。", "This brand could not be found.");

            if (restore)
            {
                if (!delistingSave.Suspended.Remove(id))
                    return MarketText.Get("这家企业的上市资格已恢复。", "This brand is already eligible again.");
                candidates.Remove(id);
                ipoArrival.Remove(id);
                IndustryRevision++;
                return MarketText.Get("上市资格已恢复。下一轮采样后按当前规则重新评估。", "Eligibility restored. The brand will be evaluated under current rules after the next sample.");
            }

            if (!HasIndustrySample)
                return MarketText.Get("等待本市第一轮经营采样，再确认退市。", "Wait for the first business sample before delisting.");
            if (!listedById.TryGetValue(id, out Listing listing) || listing.Ticker != ticker)
                return MarketText.Get("挂牌已变化，请刷新后重新确认。", "The listing changed. Check it again before confirming.");
            if (listing.Shares != 0 || HasRiskPosition(listing))
                return MarketText.Get("请先处理全部持仓，再申请退市。", "Close the entire position before delisting.");
            if (id.Length > DelistingSaveSystem.TextLimit || delistingSave.Suspended.Count >= DelistingSaveSystem.EntryLimit)
                return MarketText.Get("无法保存该企业的退市记录。", "The exchange could not store this delisting record.");

            string name = listing.DisplayName;
            delistingSave.Suspended[id] = name.Length <= DelistingSaveSystem.TextLimit ? name : id;
            candidates.Remove(id);
            ipoArrival.Remove(id);
            PublishRemoval(listing);
            if (listing.ExemptFromActiveSlots)
                return MarketText.Get($"已主动退市 {name}。该品牌暂停上市资格。", $"{name} was delisted and is now blocked from relisting.");
            return MarketText.Get($"已主动退市 {name}，释放 1 个挂牌席位。该品牌暂停上市资格。",
                $"{name} was delisted, freeing one listing seat. The brand is now blocked from relisting.");
        }

        private void PublishRemoval(Listing listing)
        {
            RemoveListing(listing);
            if (industries.TryGetValue((listing.Sector, SectorTotal), out IndustrySummary sector))
                sector.ListedBrands = System.Math.Max(0, sector.ListedBrands - 1);
            if (industries.TryGetValue((listing.Sector, listing.Product), out IndustrySummary product))
                product.ListedBrands = System.Math.Max(0, product.ListedBrands - 1);
            AnnounceDelisting(listing);
            IndustryRevision++;
            Revision++;
        }

        private void RemoveListing(Listing listing)
        {
            History.RemoveTicker(listing.Ticker);
            Book.Listings.Remove(listing);
            listedById.Remove(listing.Id);
            branchSites.Remove(listing.Id);
        }

        private void AnnounceDelistingWarning(Listing listing)
        {
            string text = listing.Shares == 0
                ? MarketText.Get($"【退市风险】{listing.DisplayName} 长期停牌，连续一个游戏日无在营网点将触发强制摘牌",
                    $"Delisting risk · {listing.DisplayName} remains halted and faces automatic delisting after one game day without active sites.")
                : MarketText.Get($"【停牌提示】{listing.DisplayName} 已长期停牌，持有者可等待复牌或前往交易面板折价清算",
                    $"Halted notice · {listing.DisplayName} remains halted; holders may await resumption or liquidate at recovery value.");
            News.PublishEvent("halted/" + listing.Id, listing.Id, text, 95, true);
        }

        private void AnnounceDelisting(Listing listing) => News.PublishEvent("delisted/" + listing.Id, null,
            MarketText.Get($"【退市摘牌】{listing.DisplayName} 正式终止挂牌，退出本地交易所", $"Delisted · {listing.DisplayName} has been removed from the exchange."),
            96, true);
    }
}
