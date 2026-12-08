using System;
using System.Collections.Generic;
using Colossal.UI.Binding;

namespace CityStockMarket
{
    public sealed partial class StockMarketUiSystem
    {
        private ValueBinding<string> chaosReceipt;
        private ValueBinding<bool> chaosAvailable;
        private RawValueBinding issuePreview;
        private List<(ReliefRecipient Recipient, int Amount)> issuePlan;
        private (string Id, int Shares, int Quote) issueSelection;
        private object issueDetails;
        private long lastChaosRequest;

        private void BindChaos()
        {
            AddBinding(chaosReceipt = new ValueBinding<string>(Group, "chaosReceipt", string.Empty));
            AddBinding(chaosAvailable = new ValueBinding<bool>(Group, "chaosAvailable", false));
            AddBinding(issuePreview = BindJson("chaosIssue", () => issueDetails));
            AddBinding(new TriggerBinding<string, int, int>(Group, "chaosPreviewIssue", OnChaosPreviewIssue));
            AddBinding(new TriggerBinding<string, int, int, string>(Group, "chaosOrder", OnChaosOrder));
        }

        private void OnChaosPreviewIssue(string id, int shares, int quote)
        {
            string error = market.QuoteIssue(id, shares, quote, out issuePlan, out string target);
            issueSelection = (id, shares, quote);
            issueDetails = new { id, shares, quote, error, target };
            issuePreview.Update();
        }

        private void OnChaosOrder(string id, int shares, int quote, string order)
        {
            string[] parts = order?.Length <= 40 ? order.Split(':') : Array.Empty<string>();
            if (parts.Length != 2 || !int.TryParse(parts[0], out int action) ||
                action < (int)FinanceAction.Margin || action > (int)FinanceAction.StabilizeMarket ||
                !long.TryParse(parts[1], out long request) || request <= lastChaosRequest)
                return;
            lastChaosRequest = request;
            List<(ReliefRecipient Recipient, int Amount)> plan = null;
            if (action == (int)FinanceAction.Subscribe)
            {
                if (issueSelection == (id, shares, quote)) plan = issuePlan;
                issuePlan = null;
                issueDetails = null;
                issuePreview.Update();
            }
            string receipt = market.ChaosOrder((FinanceAction)action, id, shares, quote, plan);
            chaosReceipt.Update($"{request}|{receipt}");
            if (action is (int)FinanceAction.SettleInquiry or (int)FinanceAction.DefyInquiry or (int)FinanceAction.StabilizeMarket)
                news.Update();
            snapshot.Update();
        }
    }
}
