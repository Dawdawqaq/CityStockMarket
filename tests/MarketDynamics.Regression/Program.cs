using System;
using System.Collections.Generic;
using CityStockMarket;

internal static class Program
{
    private static int Main()
    {
        var tests = new (string Name, Action Run)[]
        {
            ("1_StageScalingBoundaries", TestStageScalingBoundaries),
            ("2_MunicipalDebtCreditTierAndBrokerFee", TestMunicipalDebtCreditTierAndBrokerFee),
            ("3_Sentiment200SamplesCycle", TestSentiment200SamplesCycle),
            ("4_SwingSweetSpotAndBounds", TestSwingSweetSpotAndBounds),
            ("5_TaxSlowTransmissionAntiExploit", TestTaxSlowTransmissionAntiExploit),
            ("6_StaggeredEarningsAndSurprise", TestStaggeredEarningsAndSurprise),
            ("7_EventShockDecayAndDividends", TestEventShockDecayAndDividends),
            ("8_HealthyGrowingCitySentimentPositive", TestHealthyGrowingCitySentimentPositive),
            ("9_ActiveDriverMaskAndOrdering", TestActiveDriverMaskAndOrdering),
            ("10_ShortCrowdingAndSqueezeTrigger", TestShortCrowdingAndSqueezeTrigger),
            ("11_EarningsCountdownAlignment", TestEarningsCountdownAlignment),
            ("12_RegulatoryScrutinyFrontRunAndPrChoice", TestRegulatoryScrutinyFrontRunAndPrChoice),
            ("13_MultiBranchIssueAllocationConservation", TestMultiBranchIssueAllocationConservation),
            ("14_WhaleSlippageAndAntiPumpProof", TestWhaleSlippageAndAntiPumpProof),
            ("15_StabilizationCostScalingAndCap", TestStabilizationCostScalingAndCap),
            ("16_PresetResolutionAndBackwardCompatibility", TestPresetResolutionAndBackwardCompatibility),
            ("17_MildVsFullSentimentMultiplier", TestMildVsFullSentimentMultiplier)
        };

        int passed = 0;
        foreach (var test in tests)
        {
            test.Run();
            passed++;
            Console.WriteLine($"PASS {test.Name}");
        }
        Console.WriteLine($"ALL {passed}/{tests.Length} TESTS PASSED");
        return 0;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }

    private static void TestStageScalingBoundaries()
    {
        var s0 = ChaosDynamics.StageFor(false, 300, 60, 0);
        var s1 = ChaosDynamics.StageFor(true, 2_000, 500, 10);
        var s2 = ChaosDynamics.StageFor(true, 12_000, 3_000, 22);
        var s3 = ChaosDynamics.StageFor(true, 60_000, 15_000, 38);
        var s4 = ChaosDynamics.StageFor(true, 200_000, 50_000, 55);

        Require(s0.Stage == 0 && s0.RiskShareLimit == 1_000, "Stage 0 mismatch");
        Require(s1.Stage == 1 && s1.RiskShareLimit == 1_500 && s1.SpotOrderLimit == 10_000, "Stage 1 mismatch");
        Require(s2.Stage == 2 && s2.RiskShareLimit == 5_000 && s2.IssueCap == 1_000_000, "Stage 2 mismatch");
        Require(s3.Stage == 3 && s3.RiskShareLimit == 20_000 && s3.IssueCap == 4_000_000, "Stage 3 mismatch");
        Require(s4.Stage == 4 && s4.RiskShareLimit == 50_000 && s4.ReliefPerSeat == 8_000, "Stage 4 mismatch");

        // 无人口组件回退也应稳定计算而不溢出
        var fallback = ChaosDynamics.StageFor(true, 0, int.MaxValue, 60);
        Require(fallback.Stage == 4, "Fallback pop overflowed");
    }

    private static void TestMunicipalDebtCreditTierAndBrokerFee()
    {
        Require(ChaosDynamics.MunicipalDebtRatio(0, 0) == 0.0, "Zero credit limit should yield 0 debt ratio");
        Require(Math.Abs(ChaosDynamics.MunicipalDebtRatio(13_000_000, 26_000_000) - 0.50) < 1e-6, "50% debt ratio mismatch");
        Require(Math.Abs(ChaosDynamics.MunicipalDebtRatio(30_000_000, 26_000_000) - 1.0) < 1e-6, "Debt ratio should clamp at 1.0");

        Require(ChaosDynamics.CreditTier(0.15) == 0 && ChaosDynamics.BrokerFinanceFeeBps(0.15) == 50, "AAA tier mismatch");
        Require(ChaosDynamics.CreditTier(0.45) == 1 && ChaosDynamics.BrokerFinanceFeeBps(0.45) == 75, "AA tier mismatch");
        Require(ChaosDynamics.CreditTier(0.65) == 2 && ChaosDynamics.BrokerFinanceFeeBps(0.65) == 100, "A tier mismatch");
        Require(ChaosDynamics.CreditTier(0.85) == 3 && ChaosDynamics.BrokerFinanceFeeBps(0.85) == 150, "BBB tier mismatch");

        var margin = new RiskPosition(100, 10_000, 5_000, false); // notional=1,000,000¢, loan=500,000¢
        Require(margin.FinanceFee(50) == 2_500 && margin.FinanceFee(150) == 7_500, "Margin dynamic finance fee mismatch");
        long creditLowFee = margin.Close(10_000, 50, 50).PlayerCredit;
        long creditHighFee = margin.Close(10_000, 50, 150).PlayerCredit;
        Require(creditLowFee - creditHighFee == 5_000, $"Expected 5000¢ margin fee spread, got {creditLowFee - creditHighFee}");

        var shortPos = new RiskPosition(100, 10_000, 5_000, true); // notional=1,000,000¢
        Require(shortPos.FinanceFee(50) == 5_000 && shortPos.FinanceFee(150) == 15_000, "Short dynamic borrow fee mismatch");
        Require(!shortPos.NeedsLiquidation(15_850, 50, 50) && shortPos.NeedsLiquidation(15_850, 50, 150),
            "Higher municipal debt borrow fee should trigger liquidation sooner on short positions");

        var sentiment = new MarketSentimentState();
        sentiment.Step(0.0, 0, 0, 0, 0.0, 0.85, false);
        int[] strainDrivers = sentiment.ReadActiveDrivers();
        Require(Array.IndexOf(strainDrivers, (int)SentimentDriver.DebtStrain) >= 0 && sentiment.Score < 50.0,
            "High municipal debt should trigger DebtStrain sentiment drag");

        double strainedScore = sentiment.Score;
        double strainedMomentum = sentiment.Momentum;
        sentiment.Step(0.0, 0, 0, 0, 0.0, 0.25, true);
        int[] reliefDrivers = sentiment.ReadActiveDrivers();
        Require(Array.IndexOf(reliefDrivers, (int)SentimentDriver.DebtRelief) >= 0 && sentiment.Momentum > strainedMomentum,
            "Debt paydown should trigger DebtRelief sentiment boost");
        sentiment.Step(0.0, 0, 0, 0, 0.0, 0.25, true);
        sentiment.Step(0.0, 0, 0, 0, 0.0, 0.25, true);
        Require(sentiment.Score > strainedScore,
            $"Expected sustained debt paydown to lift sentiment above {strainedScore:F2}, got {sentiment.Score:F2}");
    }

    private static void TestSentiment200SamplesCycle()
    {
        var sentiment = new MarketSentimentState();
        double maxScore = 50, minScore = 50;
        int bursts = 0, rebounds = 0;
        int streakAt0 = 0, streakAt100 = 0, maxStreakExtreme = 0;

        for (int t = 1; t <= 200; t++)
        {
            double wave = Math.Sin(t * 0.14);
            double indexChangePct = wave * 1.9;
            int profitable = wave >= 0 ? 38 : 12;
            int liqs = (t == 42 || t == 135) ? 2 : 0;
            double eventDrive = (t == 41 || t == 134) ? -3.5 : (t % 32 == 0 ? 2.5 : 0.0);

            var trigger = sentiment.Step(indexChangePct, profitable, 50, liqs, eventDrive, 0.0, false);
            if (trigger == SentimentTrigger.BubbleBurst) bursts++;
            if (trigger == SentimentTrigger.PanicRebound) rebounds++;

            maxScore = Math.Max(maxScore, sentiment.Score);
            minScore = Math.Min(minScore, sentiment.Score);
            streakAt0 = sentiment.Score <= 0.01 ? streakAt0 + 1 : 0;
            streakAt100 = sentiment.Score >= 99.99 ? streakAt100 + 1 : 0;
            maxStreakExtreme = Math.Max(maxStreakExtreme, Math.Max(streakAt0, streakAt100));
        }

        Console.WriteLine($"  Sentiment range: [{minScore:F1}, {maxScore:F1}], bursts={bursts}, rebounds={rebounds}, maxExtremeStreak={maxStreakExtreme}");
        Require(maxScore >= 78.0, $"Expected peak sentiment >= 78, got {maxScore:F1}");
        Require(bursts >= 1, $"Expected >= 1 BubbleBurst in 200 samples, got {bursts}");
        Require(minScore <= 28.0, $"Expected trough sentiment <= 28, got {minScore:F1}");
        Require(rebounds >= 1 || minScore > 18.0, "Expected panic rebound when dipping below 18");
        Require(maxStreakExtreme <= 25, $"Sentiment deadlocked at extreme for {maxStreakExtreme} samples");
    }

    private static void TestSwingSweetSpotAndBounds()
    {
        var rules = MarketRules.ChaosElite;
        var sentiment = new MarketSentimentState();
        int stockCount = 12;
        var prices = new int[stockCount];
        var fairPrices = new int[stockCount];
        var velocities = new double[stockCount];
        var expectedMargins = new double[stockCount];
        var expectedWorkers = new double[stockCount];
        var activeShocks = new double[stockCount];
        var priceHistory = new List<int>[stockCount];

        for (int i = 0; i < stockCount; i++)
        {
            prices[i] = fairPrices[i] = 12_000 + i * 1_500;
            expectedMargins[i] = 0.12;
            expectedWorkers[i] = 120;
            priceHistory[i] = new List<int>();
        }

        for (int s = 1; s <= 200; s++)
        {
            double wave = Math.Sin(s * 0.15);
            int profitable = 0;
            for (int i = 0; i < stockCount; i++)
            {
                activeShocks[i] = ChaosDynamics.DecayShock(activeShocks[i]);
                double margin = 0.12 + 0.08 * Math.Sin(s * 0.18 + i * 0.7);
                if (margin > 0.06) profitable++;
                int workers = (int)Math.Round(120 + 28 * Math.Cos(s * 0.12 + i));
                var est = StockValuation.Calculate(6, workers, 150, (long)(margin * 100_000), 100_000, 10.0, 6, 120, rules.TaxSensitivity);
                fairPrices[i] = est.FairPrice;

                double jump = 0.0;
                if (ChaosDynamics.IsEarningsSample(1001 + i, s))
                {
                    ChaosDynamics.EvaluateEarningsSurprise(margin, workers, ref expectedMargins[i], ref expectedWorkers[i], out double shock);
                    if (Math.Abs(shock) > 1e-6)
                    {
                        activeShocks[i] = ChaosDynamics.Clamp(activeShocks[i] + shock, -0.22, 0.22);
                        jump += shock * 0.55;
                    }
                }

                for (int q = 0; q < 8; q++)
                {
                    uint period = (uint)((s - 1) * 8 + q + 1);
                    double mNoise = QuotePricing.MarketNoise(period, rules.Volatility);
                    int prev = prices[i];
                    int next = QuotePricing.NextPrice(
                        "Brand" + i, period, prev, fairPrices[i], mNoise, rules, ref velocities[i],
                        sentiment.FairValueMultiplier, sentiment.VolatilityMultiplier, sentiment.DownsideAcceleration,
                        activeShocks[i], q == 0 ? jump : 0.0);

                    double move = Math.Abs(next / (double)prev - 1.0);
                    double allowed = (q == 0 && Math.Abs(jump) > 1e-6) ? QuotePricing.JumpMaxMove + 0.002 : QuotePricing.MaxMove + 0.002;
                    Require(next >= ChaosDynamics.MinPrice && next <= ChaosDynamics.MaxPrice, $"Price out of bounds: {next}");
                    Require(move <= allowed, $"Single-tick move {move:P2} exceeded limit {allowed:P2}");
                    prices[i] = next;
                }
                priceHistory[i].Add(prices[i]);
            }

            sentiment.Step(wave * 1.8, profitable, stockCount, s == 65 ? 1 : 0, 0.0, 0.0, false);
        }

        var swings = new List<double>();
        for (int i = 0; i < stockCount; i++)
        {
            for (int start = 0; start + 16 <= priceHistory[i].Count; start++)
            {
                int hi = int.MinValue, lo = int.MaxValue;
                for (int k = start; k < start + 16; k++)
                {
                    hi = Math.Max(hi, priceHistory[i][k]);
                    lo = Math.Min(lo, priceHistory[i][k]);
                }
                swings.Add((hi - lo) / (double)lo);
            }
        }
        swings.Sort();
        double medianSwing = swings[swings.Count / 2];
        Console.WriteLine($"  16-sample median swing: {medianSwing:P2}");
        Require(medianSwing >= 0.08, $"Expected 16-sample median swing >= 8%, got {medianSwing:P2}");
    }

    private static void TestTaxSlowTransmissionAntiExploit()
    {
        var rules = MarketRules.ChaosElite;
        double effectiveTax = ChaosDynamics.StepEffectiveTaxRate(0, 10.0, false);
        var baseline = StockValuation.Calculate(8, 160, 200, 15_000, 100_000, effectiveTax, 8, 160, rules.TaxSensitivity);

        for (int i = 0; i < 2; i++)
            effectiveTax = ChaosDynamics.StepEffectiveTaxRate(effectiveTax, -10.0, true);
        var afterTwo = StockValuation.Calculate(8, 160, 200, 15_000, 100_000, effectiveTax, 8, 160, rules.TaxSensitivity);
        double twoSampleJump = afterTwo.FairPrice / (double)baseline.FairPrice - 1.0;
        Console.WriteLine($"  2-sample tax cut jump: {twoSampleJump:P2}");
        Require(twoSampleJump < 0.04, $"2-sample tax cut jump too large: {twoSampleJump:P2}");

        for (int i = 0; i < 12; i++)
            effectiveTax = ChaosDynamics.StepEffectiveTaxRate(effectiveTax, -10.0, true);
        var sustained = StockValuation.Calculate(8, 160, 200, 15_000, 100_000, effectiveTax, 8, 160, rules.TaxSensitivity);
        Require(sustained.FairPrice > afterTwo.FairPrice * 1.06, "Sustained tax cut should lift fair value over time");
    }

    private static void TestStaggeredEarningsAndSurprise()
    {
        var counts = new int[4];
        for (int s = 1; s <= 31; s++)
        {
            for (int g = 0; g < 4; g++)
            {
                if (ChaosDynamics.IsEarningsSample(1001 + g, s))
                    counts[g]++;
            }
        }
        for (int g = 0; g < 4; g++)
            Require(counts[g] == 1, $"Expected group {g} to report once in samples 1..31, got {counts[g]}");

        double expMargin = 0.10, expWorkers = 100;
        double beat = ChaosDynamics.EvaluateEarningsSurprise(0.28, 135, ref expMargin, ref expWorkers, out double shockBeat);
        Require(beat > 0.10 && shockBeat > 0.05, $"Expected positive earnings shock, got {shockBeat}");
        Require(expMargin > 0.10 && expWorkers > 100, "Expectation baseline should rise after beat");

        double miss = ChaosDynamics.EvaluateEarningsSurprise(-0.10, 70, ref expMargin, ref expWorkers, out double shockMiss);
        Require(miss < -0.10 && shockMiss < -0.05, $"Expected negative earnings shock, got {shockMiss}");
    }

    private static void TestEventShockDecayAndDividends()
    {
        double fireShock = ChaosDynamics.ComputeDisruptionShock(1, 1, 0.05, 0.11);
        Require(Math.Abs(fireShock + 0.11) < 1e-6, $"Single-site fire should be -11%, got {fireShock}");
        double decayed = fireShock;
        for (int i = 0; i < 10; i++) decayed = ChaosDynamics.DecayShock(decayed);
        Require(Math.Abs(decayed) < 0.005, $"Shock did not decay near zero: {decayed}");

        decimal divLoss = ChaosDynamics.MonthlyDividendRate(true, 3, -500, 10_000, 1.0m);
        decimal divLow = ChaosDynamics.MonthlyDividendRate(true, 3, 10, 10_000, 1.0m);
        decimal divHigh = ChaosDynamics.MonthlyDividendRate(true, 3, 4_000, 10_000, 1.0m);
        Require(divLoss == 0m, "Loss-making stock should pay 0 dividend");
        Require(divLow >= 0.0040m && divHigh <= 0.0150m && divHigh > divLow,
            $"Monthly dividend out of range: low={divLow}, high={divHigh}");

        decimal stdHigh = ChaosDynamics.StandardMonthlyDividendRate(true, 3, 4_000, 10_000, 1.0m);
        Require(stdHigh == 0.0025m, $"Standard monthly dividend cap mismatch: {stdHigh}");
    }

    private static void TestHealthyGrowingCitySentimentPositive()
    {
        var sentiment = new MarketSentimentState();
        double minScore = sentiment.Score;
        for (int s = 1; s <= 25; s++)
        {
            sentiment.Step(0.30, 36, 50, 0, 0.0, 0.0, false);
            minScore = Math.Min(minScore, sentiment.Score);
        }

        Console.WriteLine($"  Healthy growing city (25 samples): min={minScore:F1}, final={sentiment.Score:F1}, driver={sentiment.PrimaryDriver}");
        Require(minScore >= 48.0, $"Healthy city sentiment should never dip below 48, got {minScore:F1}");
        Require(sentiment.Score >= 65.0, $"Expected healthy growing city sentiment >= 65 after 25 samples, got {sentiment.Score:F1}");
        Require(sentiment.PrimaryDriver == SentimentDriver.ProfitStrong || sentiment.PrimaryDriver == SentimentDriver.IndexRise,
            $"Expected positive driver, got {sentiment.PrimaryDriver}");
    }

    private static void TestActiveDriverMaskAndOrdering()
    {
        var sentiment = new MarketSentimentState();
        sentiment.Step(-0.30, 46, 47, 0, 0.0, 0.0, false);
        int[] mixed = sentiment.ReadActiveDrivers();
        Require(mixed.Length == 2, $"Expected 2 drivers (ProfitStrong + IndexFall), got {mixed.Length}");
        Require(mixed[0] == (int)SentimentDriver.ProfitStrong && mixed[1] == (int)SentimentDriver.IndexFall,
            $"Expected [3, 2], got [{string.Join(",", mixed)}]");

        sentiment.ApplyImmediateImpulse(2.0, 0.8, SentimentDriver.PolicyBoost);
        int[] boosted = sentiment.ReadActiveDrivers();
        Require(boosted.Length == 3 && boosted[0] == (int)SentimentDriver.PolicyBoost,
            $"Expected PolicyBoost first after impulse, got [{string.Join(",", boosted)}]");

        sentiment.Step(0.0, 25, 50, 0, 0.0, 0.0, false);
        int[] calm = sentiment.ReadActiveDrivers();
        Require(calm.Length == 0, $"Expected empty drivers on calm trading sample, got [{string.Join(",", calm)}]");
    }

    private static void TestShortCrowdingAndSqueezeTrigger()
    {
        double crowding = 0.10;
        for (int i = 0; i < 6; i++)
            crowding = ChaosDynamics.StepShortCrowding(crowding, -0.05, -0.02, 0.80, false);

        Require(crowding >= 0.55, $"Expected short crowding >= 0.55 under heavy shorting + losses, got {crowding:F3}");
        Require(ChaosDynamics.ShouldTriggerShortSqueeze(crowding, 0.03, 0.0, false),
            "Expected squeeze trigger on +3% rally with crowded shorts");
        Require(!ChaosDynamics.ShouldTriggerShortSqueeze(crowding, 0.03, 0.0, true),
            "Should not re-trigger while already squeezing");

        double afterSqueeze = ChaosDynamics.StepShortCrowding(crowding, 0.10, 0.04, 0.0, true);
        Require(afterSqueeze < crowding, $"Expected squeezing to unwind crowding: {afterSqueeze:F3} vs {crowding:F3}");
    }

    private static void TestEarningsCountdownAlignment()
    {
        for (int sample = 1; sample <= 35; sample++)
        {
            for (int ticker = 1001; ticker <= 1004; ticker++)
            {
                int countdown = ChaosDynamics.SamplesUntilEarnings(ticker, sample);
                Require(countdown >= 1 && countdown <= 32, $"Countdown out of bounds: {countdown}");
                Require(ChaosDynamics.IsEarningsSample(ticker, sample + countdown),
                    $"Ticker {ticker} at sample {sample}+{countdown} is not an earnings sample");
                for (int k = 1; k < countdown; k++)
                    Require(!ChaosDynamics.IsEarningsSample(ticker, sample + k),
                        $"Found earlier earnings sample at {sample}+{k} before countdown {countdown}");
            }
        }
    }

    private static void TestRegulatoryScrutinyFrontRunAndPrChoice()
    {
        var reg = new RegulatoryState();
        Require(!reg.AddScrutiny(42.0, 1, 2, 50_000_000L), "First 42 scrutiny should not trigger inquiry");
        Require(!reg.AddScrutiny(42.0, 1, 2, 50_000_000L), "84 scrutiny should not trigger inquiry yet");
        reg.DecayStep();
        Require(Math.Abs(reg.Scrutiny - 81.5) < 1e-6, $"Expected decay to 81.5, got {reg.Scrutiny:F2}");

        bool triggered = reg.AddScrutiny(32.0, 1, 2, 200_000_000L);
        Require(triggered && reg.InquiryActive, "Expected inquiry to activate at 100 scrutiny");
        Require(reg.PendingFineCents == 24_000_000L, $"Expected ₡240,000 fine (12% of ₡2M), got {reg.PendingFineCents}");

        reg.Resolve(true, out long defyFine);
        Require(defyFine == 12_000_000L && !reg.InquiryActive && reg.Scrutiny == 45.0,
            $"Unexpected defy resolution: fine={defyFine}, active={reg.InquiryActive}, scrutiny={reg.Scrutiny}");

        Require(reg.AddScrutiny(60.0, 1, 2, 200_000_000L), "Second inquiry should trigger at 45+60>=100");
        reg.Resolve(false, out long settleFine);
        Require(settleFine == 24_000_000L && !reg.InquiryActive && reg.Scrutiny == 15.0,
            $"Unexpected settle resolution: fine={settleFine}, scrutiny={reg.Scrutiny}");
    }

    private static void TestMultiBranchIssueAllocationConservation()
    {
        var caps = new[] { 500_000, 300_000, 200_000 };
        var allocs = new int[3];
        Require(ChaosDynamics.AllocateIssueAcrossBranches(750_000, caps, allocs), "Expected multi-branch issue to succeed");
        long sum = 0;
        for (int i = 0; i < caps.Length; i++)
        {
            Require(allocs[i] > 0 && allocs[i] <= caps[i], $"Allocation out of cap at {i}: {allocs[i]} vs {caps[i]}");
            sum += allocs[i];
        }
        Require(sum == 750_000, $"Conservation mismatch: {sum} vs 750000");

        Require(!ChaosDynamics.AllocateIssueAcrossBranches(1_200_000, caps, allocs), "Should reject over-capacity allocation");
    }

    private static void TestWhaleSlippageAndAntiPumpProof()
    {
        int workers = 80;
        int issueCap = 1_000_000;
        double smallSlip = ChaosDynamics.ComputeOrderSlippageRate(2_000_000L, workers, issueCap);
        Require(smallSlip == 0.0, $"Small order should have 0 slippage, got {smallSlip}");

        long whaleNotional = 80_000_000L;
        double whaleSlip = ChaosDynamics.ComputeOrderSlippageRate(whaleNotional, workers, issueCap);
        Require(whaleSlip > 0.01 && whaleSlip <= 0.035, $"Whale slippage out of range: {whaleSlip}");

        int basePrice = 20_000;
        int buyFill = ChaosDynamics.ApplyOrderSlippagePrice(basePrice, true, whaleSlip);
        double impact = ChaosDynamics.WhalePriceImpactRate(whaleSlip);
        int postBuyPrice = (int)Math.Round(basePrice * (1.0 + impact));
        double sellSlip = ChaosDynamics.ComputeOrderSlippageRate(whaleNotional, workers, issueCap);
        int sellFill = ChaosDynamics.ApplyOrderSlippagePrice(postBuyPrice, false, sellSlip);
        Require(sellFill < buyFill, $"Anti-pump violated: buyFill={buyFill}, sellFill={sellFill}");
    }

    private static void TestStabilizationCostScalingAndCap()
    {
        Require(ChaosDynamics.StabilizationCostCents(1) == 30_000_000L, "Stage 1 stabilization cost mismatch");
        Require(ChaosDynamics.StabilizationCostCents(4) == 2_000_000_000L, "Stage 4 stabilization cost mismatch");
        Require(Math.Abs(ChaosDynamics.StabilizedSentimentScore(20.0) - 36.0) < 1e-6, "Expected +16 from 20 to 36");
        Require(Math.Abs(ChaosDynamics.StabilizedSentimentScore(55.0) - 65.0) < 1e-6, "Expected cap at 65");
        Require(Math.Abs(ChaosDynamics.StabilizedSentimentScore(72.0) - 72.0) < 1e-6, "Should never lower score above 65");
    }

    private static void TestPresetResolutionAndBackwardCompatibility()
    {
        var relaxed = MarketRules.Resolve(MarketPreset.Relaxed, ValuationHint.Exact, 200, 200, 200, 50, 50, true);
        Require(relaxed.Hint == ValuationHint.Band && relaxed.CommissionBps == 15 && relaxed.RecoveryPercent == 80,
            "Relaxed preset values mismatch");
        Require(!relaxed.MarketRegulation && !relaxed.HighDividendScale,
            "Relaxed preset should disable regulation and keep standard dividend curve");

        var elite = MarketRules.Resolve(MarketPreset.Elite, ValuationHint.Band, 100, 100, 100, 15, 80, false);
        Require(elite.Signature == MarketRules.ChaosElite.Signature, "Elite preset should match ChaosElite");
        Require(elite.Hint == ValuationHint.None && elite.CommissionBps == 50 && elite.MarketRegulation && elite.HighDividendScale,
            "Elite preset flags mismatch");

        var customOff = MarketRules.Resolve(MarketPreset.Custom, ValuationHint.Exact, 125, 150, 125, 45, 70, false);
        Require(customOff.CommissionBps == 45 && !customOff.MarketRegulation && !customOff.HighDividendScale,
            "Custom preset (regulation off) mismatch");

        var customOn = MarketRules.Resolve(MarketPreset.Custom, ValuationHint.Band, 125, 150, 125, 50, 70, true);
        Require(customOn.CommissionBps == 50 && customOn.MarketRegulation && !customOn.HighDividendScale,
            "Custom preset (regulation on) mismatch");
    }

    private static void TestMildVsFullSentimentMultiplier()
    {
        var s = new MarketSentimentState();
        s.Load(95.0, 2.0, 0, 0);
        double fullHigh = s.EffectiveFairValueMultiplier(true);
        double mildHigh = s.EffectiveFairValueMultiplier(false);
        Require(fullHigh > mildHigh && mildHigh > 1.0, $"High mood mild multiplier unexpected: full={fullHigh}, mild={mildHigh}");
        Require(Math.Abs((mildHigh - 1.0) * 2.0 - (fullHigh - 1.0)) < 1e-9, "Mild high multiplier should be exact half amplitude");

        s.Load(5.0, -3.0, 0, 0);
        double fullLow = s.EffectiveFairValueMultiplier(true);
        double mildLow = s.EffectiveFairValueMultiplier(false);
        Require(fullLow < mildLow && mildLow < 1.0, $"Low mood mild multiplier unexpected: full={fullLow}, mild={mildLow}");
        Require(Math.Abs((1.0 - mildLow) * 2.0 - (1.0 - fullLow)) < 1e-9, "Mild low multiplier should be exact half amplitude");
    }
}
