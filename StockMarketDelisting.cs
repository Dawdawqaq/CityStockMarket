namespace CityStockMarket
{
    public sealed partial class StockMarketSystem
    {
        internal string LiquidateHalted(string id, int shares, int quotedPrice, MarketRules rules)
        {
            string receipt = Book.LiquidateHalted(id, shares, quotedPrice, rules.RecoveryPercent, rules.CommissionBps, out Listing listing);
            if (listing == null) return receipt;

            RemoveListing(listing);
            if (industries.TryGetValue((listing.Sector, SectorTotal), out IndustrySummary sector))
                sector.ListedBrands = System.Math.Max(0, sector.ListedBrands - 1);
            if (industries.TryGetValue((listing.Sector, listing.Product), out IndustrySummary product))
                product.ListedBrands = System.Math.Max(0, product.ListedBrands - 1);
            AnnounceDelisting(listing);
            IndustryRevision++;
            Revision++;
            return receipt;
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
                ? MarketText.Get($"退市预警　{listing.DisplayName} 已长期停牌，连续一个游戏日无营业点将自动退市。",
                    $"Delisting warning · {listing.DisplayName} has been halted and will be delisted after one game day without local operations.")
                : MarketText.Get($"退市预警　{listing.DisplayName} 已长期停牌。可以继续等待复牌，或手动清算持仓。",
                    $"Delisting warning · {listing.DisplayName} has been halted. You can wait for trading to resume or liquidate your position.");
            News.PublishEvent("halted/" + listing.Id, listing.Id, text, 95, true);
        }

        private void AnnounceDelisting(Listing listing) => News.PublishEvent("delisted/" + listing.Id, null,
            MarketText.Get($"退市公告　{listing.DisplayName} 已从交易所退市。", $"Delisting · {listing.DisplayName} has left the exchange."),
            96, true);
    }
}
