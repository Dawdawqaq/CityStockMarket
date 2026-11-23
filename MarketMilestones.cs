namespace CityStockMarket
{
    internal sealed class MarketMilestones
    {
        private static readonly int[] IndexThresholds = { 1_000, 2_000, 5_000, 10_000 };
        private int previousIndex;
        private int crossedThresholds;
        private int highestStage = -1;

        internal void Reset()
        {
            previousIndex = crossedThresholds = 0;
            highestStage = -1;
        }

        internal int ObserveIndex(int value)
        {
            if (value <= 0) return 0;
            int highestCrossed = 0;
            for (int index = 0; index < IndexThresholds.Length; index++)
            {
                int threshold = IndexThresholds[index] * 100;
                int bit = 1 << index;
                if (value < threshold || (crossedThresholds & bit) != 0) continue;
                crossedThresholds |= bit;
                if (previousIndex > 0 && previousIndex < threshold) highestCrossed = IndexThresholds[index];
            }
            previousIndex = value;
            return highestCrossed;
        }

        internal bool ObserveStage(int stage)
        {
            if (stage <= highestStage) return false;
            bool promoted = highestStage >= 0;
            highestStage = stage;
            return promoted;
        }
    }
}
