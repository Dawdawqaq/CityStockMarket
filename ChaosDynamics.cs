using System;
using System.Collections.Generic;

namespace CityStockMarket
{
    internal enum SentimentTrigger
    {
        None,
        BubbleBurst,
        PanicRebound
    }

    internal enum SentimentDriver
    {
        None = 0,
        IndexRise = 1,
        IndexFall = 2,
        ProfitStrong = 3,
        ProfitWeak = 4,
        PolicyBoost = 5,
        TaxHike = 6,
        Disruption = 7,
        Liquidation = 8,
        BubbleBurst = 9,
        PanicRebound = 10,
        PoolGain = 11,
        PoolLoss = 12,
        EarningsBeat = 13,
        EarningsMiss = 14,
        ShortSqueeze = 15,
        Scrutiny = 16
    }

    internal readonly struct ChaosStageRules
    {
        internal readonly int Stage;
        internal readonly int SpotOrderLimit;
        internal readonly int RiskShareLimit;
        internal readonly int IssueCap;
        internal readonly int ReliefGlobalCap;
        internal readonly int ReliefPerSeat;
        internal readonly long ResidentCapitalLimit;
        internal readonly int ResidentMaxContribution;
        internal readonly int ResidentReserve;
        internal readonly int ResidentPercent;

        internal ChaosStageRules(
            int stage,
            int spotOrderLimit,
            int riskShareLimit,
            int issueCap,
            int reliefGlobalCap,
            int reliefPerSeat,
            long residentCapitalLimit,
            int residentMaxContribution,
            int residentReserve,
            int residentPercent)
        {
            Stage = stage;
            SpotOrderLimit = spotOrderLimit;
            RiskShareLimit = riskShareLimit;
            IssueCap = issueCap;
            ReliefGlobalCap = reliefGlobalCap;
            ReliefPerSeat = reliefPerSeat;
            ResidentCapitalLimit = residentCapitalLimit;
            ResidentMaxContribution = residentMaxContribution;
            ResidentReserve = residentReserve;
            ResidentPercent = residentPercent;
        }
    }

    internal sealed class MarketSentimentState
    {
        internal const double DefaultScore = 50.0;
        internal const double MinMomentum = -6.0;
        internal const double MaxMomentum = 6.0;

        internal double Score { get; private set; } = DefaultScore;
        internal double Momentum { get; private set; }
        internal int OverheatTicks { get; private set; }
        internal int PanicTicks { get; private set; }
        internal SentimentDriver PrimaryDriver { get; private set; }
        internal int ActiveDriverMask { get; private set; }

        /// <summary>0=极度恐慌, 1=悲观承压, 2=冷静观望, 3=乐观躁动, 4=狂热泡沫。</summary>
        internal int Band => Score < 20.0 ? 0 : Score < 40.0 ? 1 : Score < 60.0 ? 2 : Score < 80.0 ? 3 : 4;

        internal double FairValueMultiplier
        {
            get
            {
                double s = (Score - 50.0) / 50.0;
                return s >= 0.0
                    ? 1.0 + 0.38 * Math.Pow(s, 1.35)
                    : 1.0 - 0.34 * Math.Pow(-s, 1.25);
            }
        }

        internal double EffectiveFairValueMultiplier(bool fullIntensity) =>
            fullIntensity ? FairValueMultiplier : 1.0 + (FairValueMultiplier - 1.0) * 0.5;

        internal double VolatilityMultiplier
        {
            get
            {
                double s = (Score - 50.0) / 50.0;
                return 1.0 + 0.65 * Math.Abs(s);
            }
        }

        internal double EffectiveVolatilityMultiplier(bool fullIntensity) =>
            fullIntensity ? VolatilityMultiplier : 1.0 + (VolatilityMultiplier - 1.0) * 0.5;

        internal double DownsideAcceleration
        {
            get
            {
                double s = (Score - 50.0) / 50.0;
                return s < -0.2 && Momentum < -2.0 ? 1.25 : 1.0;
            }
        }

        internal void Reset() => Load(DefaultScore, 0.0, 0, 0);

        internal void Load(double score, double momentum, int overheatTicks, int panicTicks)
        {
            Score = ChaosDynamics.Clamp(score, 0.0, 100.0);
            Momentum = ChaosDynamics.Clamp(momentum, MinMomentum, MaxMomentum);
            OverheatTicks = Math.Max(0, overheatTicks);
            PanicTicks = Math.Max(0, panicTicks);
            PrimaryDriver = SentimentDriver.None;
            ActiveDriverMask = 0;
        }

        internal void ApplyImmediateImpulse(double deltaScore, double deltaMomentum, SentimentDriver driver = SentimentDriver.None)
        {
            Score = ChaosDynamics.Clamp(Score + deltaScore, 0.0, 100.0);
            Momentum = ChaosDynamics.Clamp(Momentum + deltaMomentum, MinMomentum, MaxMomentum);
            if (driver != SentimentDriver.None)
            {
                PrimaryDriver = driver;
                ActiveDriverMask |= 1 << (int)driver;
            }
        }

        internal SentimentTrigger Step(
            double indexChangePct,
            int profitableStocks,
            int reportingStocks,
            int forcedLiquidations,
            double eventDrive,
            double residentPoolNavRatio,
            bool residentPoolHasUnits,
            SentimentDriver eventHint = SentimentDriver.None,
            int eventDriverMask = 0)
        {
            double indexDrive = ChaosDynamics.Clamp(indexChangePct * 2.5, -5.0, 5.0);
            double breadth = reportingStocks > 0 ? (profitableStocks + 3.0) / (reportingStocks + 5.0) : 0.55;
            double breadthDrive = ChaosDynamics.Clamp((breadth - 0.55) * 8.0, -2.6, 2.6);
            double liqDrive = Math.Max(-16.5, -5.5 * Math.Max(0, forcedLiquidations));
            double shockDrive = ChaosDynamics.Clamp(eventDrive, -10.0, 8.0);
            double poolDrive = !residentPoolHasUnits ? 0.0 : residentPoolNavRatio < 0.90 ? -1.5 : residentPoolNavRatio > 1.01 ? 0.4 : 0.0;
            double drive = indexDrive + breadthDrive + liqDrive + shockDrive + poolDrive;

            int mask = BuildActiveDriverMask(
                forcedLiquidations, indexDrive, breadthDrive, poolDrive, shockDrive, eventHint, eventDriverMask);

            if (Score >= 82.0)
            {
                OverheatTicks++;
                PanicTicks = 0;
                if ((OverheatTicks >= 5 && (indexChangePct < 0.0 || eventDrive <= -2.0 || forcedLiquidations > 0)) || OverheatTicks >= 10)
                {
                    Momentum = -5.5;
                    Score = ChaosDynamics.Clamp(Score - 14.0, 0.0, 100.0);
                    OverheatTicks = 0;
                    PrimaryDriver = SentimentDriver.BubbleBurst;
                    ActiveDriverMask = mask | (1 << (int)SentimentDriver.BubbleBurst);
                    return SentimentTrigger.BubbleBurst;
                }
            }
            else if (Score < 75.0)
            {
                OverheatTicks = 0;
            }

            if (Score <= 18.0)
            {
                PanicTicks++;
                OverheatTicks = 0;
                if ((PanicTicks >= 4 && forcedLiquidations == 0 && eventDrive >= -1.0) || PanicTicks >= 8)
                {
                    Momentum = 4.5;
                    Score = ChaosDynamics.Clamp(Score + 10.0, 0.0, 100.0);
                    PanicTicks = 0;
                    PrimaryDriver = SentimentDriver.PanicRebound;
                    ActiveDriverMask = mask | (1 << (int)SentimentDriver.PanicRebound);
                    return SentimentTrigger.PanicRebound;
                }
            }
            else if (Score > 25.0)
            {
                PanicTicks = 0;
            }

            double pull = (50.0 - Score) * 0.035;
            Momentum = ChaosDynamics.Clamp(Momentum * 0.78 + drive * 0.24 + pull * 0.28, MinMomentum, MaxMomentum);
            Score = ChaosDynamics.Clamp(Score + Momentum, 0.0, 100.0);
            PrimaryDriver = SelectPrimaryDriver(forcedLiquidations, shockDrive, indexDrive, breadthDrive, eventHint);
            ActiveDriverMask = mask;
            return SentimentTrigger.None;
        }

        internal int[] ReadActiveDrivers()
        {
            if (ActiveDriverMask == 0 && PrimaryDriver == SentimentDriver.None)
                return Array.Empty<int>();

            var result = new List<int>(8);
            int seenMask = 0;
            if (PrimaryDriver != SentimentDriver.None)
            {
                int primary = (int)PrimaryDriver;
                result.Add(primary);
                seenMask |= 1 << primary;
            }

            AppendMaskedDrivers(result, ActiveDriverMask, ref seenMask,
                SentimentDriver.PanicRebound,
                SentimentDriver.PolicyBoost,
                SentimentDriver.ShortSqueeze,
                SentimentDriver.EarningsBeat,
                SentimentDriver.IndexRise,
                SentimentDriver.ProfitStrong,
                SentimentDriver.PoolGain);
            AppendMaskedDrivers(result, ActiveDriverMask, ref seenMask,
                SentimentDriver.BubbleBurst,
                SentimentDriver.Scrutiny,
                SentimentDriver.Liquidation,
                SentimentDriver.Disruption,
                SentimentDriver.TaxHike,
                SentimentDriver.EarningsMiss,
                SentimentDriver.IndexFall,
                SentimentDriver.ProfitWeak,
                SentimentDriver.PoolLoss);

            return result.ToArray();
        }

        private static void AppendMaskedDrivers(
            List<int> result,
            int mask,
            ref int seenMask,
            params SentimentDriver[] order)
        {
            foreach (SentimentDriver driver in order)
            {
                int bit = 1 << (int)driver;
                if ((mask & bit) != 0 && (seenMask & bit) == 0)
                {
                    result.Add((int)driver);
                    seenMask |= bit;
                }
            }
        }

        private static int BuildActiveDriverMask(
            int forcedLiquidations,
            double indexDrive,
            double breadthDrive,
            double poolDrive,
            double shockDrive,
            SentimentDriver eventHint,
            int eventDriverMask)
        {
            int mask = 0;
            if (forcedLiquidations > 0)
                mask |= 1 << (int)SentimentDriver.Liquidation;
            if (indexDrive >= 0.35)
                mask |= 1 << (int)SentimentDriver.IndexRise;
            else if (indexDrive <= -0.35)
                mask |= 1 << (int)SentimentDriver.IndexFall;
            if (breadthDrive >= 0.35)
                mask |= 1 << (int)SentimentDriver.ProfitStrong;
            else if (breadthDrive <= -0.35)
                mask |= 1 << (int)SentimentDriver.ProfitWeak;
            if (poolDrive >= 0.35)
                mask |= 1 << (int)SentimentDriver.PoolGain;
            else if (poolDrive <= -0.35)
                mask |= 1 << (int)SentimentDriver.PoolLoss;
            if (eventDriverMask != 0)
                mask |= eventDriverMask;
            else if (Math.Abs(shockDrive) >= 0.35)
                mask |= 1 << (int)(eventHint != SentimentDriver.None ? eventHint : (shockDrive >= 0.0 ? SentimentDriver.PolicyBoost : SentimentDriver.Disruption));
            return mask;
        }

        private static SentimentDriver SelectPrimaryDriver(
            int forcedLiquidations,
            double shockDrive,
            double indexDrive,
            double breadthDrive,
            SentimentDriver eventHint)
        {
            if (forcedLiquidations > 0)
                return SentimentDriver.Liquidation;
            double absShock = Math.Abs(shockDrive);
            double absIndex = Math.Abs(indexDrive);
            double absBreadth = Math.Abs(breadthDrive);
            double best = Math.Max(absShock, Math.Max(absIndex, absBreadth));
            if (best < 0.35)
                return SentimentDriver.None;
            if (absShock >= absIndex && absShock >= absBreadth)
                return eventHint != SentimentDriver.None ? eventHint : (shockDrive >= 0.0 ? SentimentDriver.PolicyBoost : SentimentDriver.Disruption);
            if (absIndex >= absBreadth)
                return indexDrive >= 0.0 ? SentimentDriver.IndexRise : SentimentDriver.IndexFall;
            return breadthDrive >= 0.0 ? SentimentDriver.ProfitStrong : SentimentDriver.ProfitWeak;
        }
    }

    internal static class ChaosDynamics
    {
        internal const int MinPrice = 500;
        internal const int MaxPrice = 100_000;
        internal const int BasisPointScale = 10_000;
        internal const int MaxRiskShareLimit = 50_000;
        internal const long MaxResidentCapitalLimit = 10_000_000_000L;
        internal const long MaxResidentUnitLimit = 100_000_000_000_000L;

        private static readonly ChaosStageRules[] Stages =
        {
            new ChaosStageRules(0, 10_000, 1_000, 200_000, 200_000, 1_000, 150_000_000L, 500, 2_000, 3),
            new ChaosStageRules(1, 10_000, 1_500, 250_000, 250_000, 1_000, 200_000_000L, 800, 2_500, 3),
            new ChaosStageRules(2, 20_000, 5_000, 1_000_000, 1_000_000, 2_000, 800_000_000L, 2_000, 4_000, 3),
            new ChaosStageRules(3, 50_000, 20_000, 4_000_000, 4_000_000, 4_000, 3_000_000_000L, 5_000, 6_000, 3),
            new ChaosStageRules(4, 100_000, 50_000, 10_000_000, 10_000_000, 8_000, 10_000_000_000L, 12_000, 8_000, 4)
        };

        internal static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));

        internal static long CommissionFor(long value, int commissionBps) =>
            (value * commissionBps + BasisPointScale / 2) / BasisPointScale;

        internal static decimal MonthlyDividendRate(bool active, int reportingLocations, long profit, long income, decimal multiplier) =>
            active && reportingLocations > 0 && profit > 0 && income > 0
                ? multiplier * (.0040m + .0110m * Math.Min(profit / (decimal)income / .35m, 1m))
                : 0m;

        internal static decimal StandardMonthlyDividendRate(bool active, int reportingLocations, long profit, long income, decimal multiplier) =>
            active && reportingLocations > 0 && profit > 0 && income > 0
                ? multiplier * (.0005m + .0020m * Math.Min(profit / (decimal)income / .40m, 1m))
                : 0m;

        internal static ChaosStageRules StageFor(bool hasBaseline, int population, long totalWorkers, int listedCount)
        {
            if (!hasBaseline) return Stages[0];
            int effectivePop = population > 0 ? population : (int)Math.Min(int.MaxValue, Math.Max(0L, totalWorkers) * 2L);
            if (effectivePop >= 120_000 && totalWorkers >= 30_000 && listedCount >= 45) return Stages[4];
            if (effectivePop >= 30_000 && totalWorkers >= 8_000 && listedCount >= 30) return Stages[3];
            if (effectivePop >= 5_000 && totalWorkers >= 1_200 && listedCount >= 15) return Stages[2];
            return Stages[1];
        }

        internal static (int Population, long Workers, int Listed) NextStageTarget(int stage) => stage switch
        {
            0 => (0, 100, 0),
            1 => (5_000, 1_200, 15),
            2 => (30_000, 8_000, 30),
            3 => (120_000, 30_000, 45),
            _ => (0, 0, 0)
        };

        internal static double StepEffectiveTaxRate(double currentEffective, double observedTaxRate, bool initialized) =>
            !initialized ? observedTaxRate : currentEffective + (observedTaxRate - currentEffective) * 0.14;

        internal static double DecayShock(double shock) => Math.Abs(shock) < 0.004 ? 0.0 : shock * 0.72;

        internal static double ComputeDisruptionShock(int affected, int total, double minShock, double maxShock)
        {
            double ratio = Clamp((double)affected / Math.Max(1, total), 0.0, 1.0);
            return -(minShock + (maxShock - minShock) * Math.Sqrt(ratio));
        }

        internal static bool IsEarningsSample(int ticker, int sampleCounter) =>
            sampleCounter >= 16 && (sampleCounter % 4 == 0) && (Math.Abs(ticker) % 4 == ((sampleCounter / 4) % 4));

        internal static int SamplesUntilEarnings(int ticker, int sampleCounter)
        {
            for (int d = 1; d <= 32; d++)
            {
                if (IsEarningsSample(ticker, sampleCounter + d))
                    return d;
            }
            return 16;
        }

        internal static double EvaluateEarningsSurprise(
            double currentMargin,
            int currentWorkers,
            ref double expectedMargin,
            ref double expectedWorkers,
            out double shock)
        {
            double marginSurprise = currentMargin - expectedMargin;
            double scaleSurprise = Clamp((currentWorkers - expectedWorkers) / Math.Max(20.0, expectedWorkers), -0.5, 0.5);
            double surprise = 0.65 * marginSurprise + 0.35 * scaleSurprise;
            shock = Math.Abs(surprise) >= 0.06 ? Clamp(surprise * 0.42, -0.14, 0.14) : 0.0;
            expectedMargin = expectedMargin * 0.60 + currentMargin * 0.40;
            expectedWorkers = expectedWorkers * 0.60 + currentWorkers * 0.40;
            return surprise;
        }

        internal static double StepShortCrowding(
            double current,
            double margin,
            double priceChangePct,
            double playerShortRatio,
            bool squeezing)
        {
            if (squeezing)
                return Clamp(current * 0.55, 0.0, 1.0);

            double npcTarget = Clamp(
                0.10 + (margin < 0.05 ? (0.05 - margin) * 1.4 : 0.0) + (priceChangePct < -0.01 ? Math.Min(0.18, -priceChangePct * 2.5) : -0.04),
                0.04,
                0.52);
            double target = Clamp(npcTarget + Clamp(playerShortRatio, 0.0, 1.0) * 0.55, 0.04, 0.95);
            return Clamp(current + (target - current) * 0.30, 0.0, 0.95);
        }

        internal static bool ShouldTriggerShortSqueeze(double crowding, double sampleReturn, double earningsSurprise, bool squeezing) =>
            !squeezing && crowding >= 0.55 && (sampleReturn >= 0.025 || earningsSurprise >= 0.06);

        internal static long HeavyTradeThresholdCents(int stageIssueCap) =>
            Math.Max(2_500_000L, (long)stageIssueCap * 15L);

        internal static long InquiryFineCents(int stage, long totalEquityCents)
        {
            long baseFine = stage switch
            {
                0 or 1 => 3_000_000L,
                2 => 12_000_000L,
                3 => 50_000_000L,
                _ => 150_000_000L
            };
            long cap = stage switch
            {
                0 or 1 => 8_000_000L,
                2 => 30_000_000L,
                3 => 120_000_000L,
                _ => 350_000_000L
            };
            long scaled = Math.Max(0L, totalEquityCents) * 12L / 100L;
            return Math.Min(cap, Math.Max(baseFine, scaled));
        }

        internal static bool AllocateIssueAcrossBranches(int totalAmount, IReadOnlyList<int> capacities, int[] allocations)
        {
            if (totalAmount <= 0 || capacities == null || capacities.Count == 0 || allocations == null || allocations.Length < capacities.Count)
                return false;

            long totalCap = 0L;
            for (int i = 0; i < capacities.Count; i++)
            {
                allocations[i] = 0;
                totalCap += Math.Max(0, capacities[i]);
            }
            if (totalCap < totalAmount)
                return false;

            int allocated = 0;
            for (int i = 0; i < capacities.Count; i++)
            {
                int cap = Math.Max(0, capacities[i]);
                if (cap == 0) continue;
                int share = (int)Math.Min(cap, (long)totalAmount * cap / totalCap);
                allocations[i] = share;
                allocated += share;
            }

            int remainder = totalAmount - allocated;
            for (int i = 0; i < capacities.Count && remainder > 0; i++)
            {
                int room = Math.Max(0, capacities[i]) - allocations[i];
                if (room <= 0) continue;
                int add = Math.Min(remainder, room);
                allocations[i] += add;
                remainder -= add;
            }
            return remainder == 0;
        }

        internal static long WhaleLiquidityCents(int workers, int stageIssueCap) =>
            Math.Max((long)stageIssueCap * 15L, Math.Max(10L, workers) * 400_000L);

        internal static double ComputeOrderSlippageRate(long notionalCents, int workers, int stageIssueCap, long sameDirPressureCents = 0L)
        {
            long liquidity = WhaleLiquidityCents(workers, stageIssueCap);
            double ratio = (Math.Max(0L, notionalCents) + Math.Max(0L, sameDirPressureCents)) / (double)liquidity;
            return ratio <= 0.25 ? 0.0 : Clamp(0.012 * Math.Sqrt(ratio - 0.25), 0.0, 0.035);
        }

        internal static int ApplyOrderSlippagePrice(int price, bool buy, double slippageRate)
        {
            if (slippageRate <= 0.0)
                return price;
            double mult = buy ? (1.0 + slippageRate) : (1.0 - slippageRate);
            return (int)Clamp(Math.Round(price * mult), MinPrice, MaxPrice);
        }

        internal static double WhalePriceImpactRate(double slippageRate) => slippageRate * 0.55;

        internal static long StabilizationCostCents(int stage) => stage switch
        {
            0 or 1 => 30_000_000L,
            2 => 150_000_000L,
            3 => 600_000_000L,
            _ => 2_000_000_000L
        };

        internal static double StabilizedSentimentScore(double currentScore) =>
            Math.Max(currentScore, Math.Min(65.0, currentScore + 16.0));
    }

    internal sealed class RegulatoryState
    {
        internal double Scrutiny { get; private set; }
        internal bool InquiryActive { get; private set; }
        internal long PendingFineCents { get; private set; }
        internal int TriggerSector { get; private set; } = -1;

        internal void Reset() => Load(0.0, false, 0L);

        internal void Load(double scrutiny, bool inquiryActive, long pendingFineCents)
        {
            Scrutiny = ChaosDynamics.Clamp(scrutiny, 0.0, 100.0);
            InquiryActive = inquiryActive;
            PendingFineCents = inquiryActive ? Math.Max(0L, pendingFineCents) : 0L;
            TriggerSector = -1;
        }

        internal void DecayStep()
        {
            if (!InquiryActive)
                Scrutiny = ChaosDynamics.Clamp(Scrutiny - 2.5, 0.0, 100.0);
        }

        internal bool AddScrutiny(double delta, int sector, int stage, long totalEquityCents)
        {
            if (InquiryActive || delta <= 0.0)
                return false;
            Scrutiny = ChaosDynamics.Clamp(Scrutiny + delta, 0.0, 100.0);
            if (Scrutiny < 100.0)
                return false;

            InquiryActive = true;
            PendingFineCents = ChaosDynamics.InquiryFineCents(stage, totalEquityCents);
            TriggerSector = sector;
            return true;
        }

        internal void Resolve(bool defy, out long fineDueCents)
        {
            fineDueCents = defy ? (PendingFineCents + 1L) / 2L : PendingFineCents;
            InquiryActive = false;
            PendingFineCents = 0L;
            Scrutiny = defy ? 45.0 : 15.0;
        }
    }
}
