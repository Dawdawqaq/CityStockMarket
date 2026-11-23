using System.Diagnostics;
using Colossal.Logging;
using Game;
using Game.Simulation;

namespace CityStockMarket
{
    public sealed partial class SimulationBenchmarkSystem : GameSystemBase
    {
        private const int WarmupSeconds = 15;
        private const int MeasurementSeconds = 120;

        private SimulationSystem simulation;
        private ILog benchmarkLog;
        private long warmupStartedAt;
        private long measurementStartedAt;
        private uint initialFrame;

        public override int GetUpdateInterval(SystemUpdatePhase phase) => 64;

        protected override void OnCreate()
        {
            base.OnCreate();
            simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            benchmarkLog = LogManager.GetLogger($"CityStockMarket-{Mod.BenchmarkMode}").SetShowsErrorsInUI(false);
        }

        protected override void OnUpdate()
        {
            long now = Stopwatch.GetTimestamp();
            if (warmupStartedAt == 0)
                warmupStartedAt = now;

            if (measurementStartedAt == 0)
            {
                if (now - warmupStartedAt < WarmupSeconds * Stopwatch.Frequency)
                    return;

                // 预热后同时记录模拟帧和单调时钟，避免受系统时间调整影响。
                initialFrame = simulation.frameIndex;
                measurementStartedAt = now;
                benchmarkLog.Info($"模拟测速开始 startFrame={initialFrame}");
                return;
            }

            double elapsed = (now - measurementStartedAt) / (double)Stopwatch.Frequency;
            if (elapsed < MeasurementSeconds)
                return;

            uint frames = unchecked(simulation.frameIndex - initialFrame);
            benchmarkLog.Info($"模拟测速完成 mode={Mod.BenchmarkMode} elapsedSeconds={elapsed:F3} " +
                              $"simulationFrames={frames} simulationFramesPerSecond={frames / elapsed:F3}");
            Enabled = false;
        }
    }
}
