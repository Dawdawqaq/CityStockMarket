import { MarketText, useMarketText } from "./i18n";
import React, { useEffect, useState } from "react";
import { bindValue, trigger, useValue } from "cs2/api";
import { Tooltip } from "cs2/ui";
import { bindJsonValue, useJsonValue } from "./jsonBinding";
import { nextFinanceRequest } from "./ChaosPanel";

type HistoryPoint = [month: number, value: number, listed?: number];
interface GrowthData {
    range: number;
    valid: boolean;
    baseline: boolean;
    progress?: { workers: number; locations: number; reporting: number; minWorkers: number; minLocations: number; minReporting: number };
    latest: number;
    change?: number;
    firstScoreAfterLoad?: boolean;
    breakdown?: { scale: number; quality: number; margin: number; utilization: number; breadth: number };
    listed: number;
    periodsPerYear: number;
    points: HistoryPoint[];
}
export interface SentimentState {
    score: number;
    band: number;
    driver?: number;
    drivers?: number[];
    momentum: number;
    fairMultiplier: number;
    stage: number;
    stagePop: number;
    nextPop: number;
    nextWorkers: number;
    nextListed: number;
    finite?: boolean;
    stabilizeCost?: number;
    stabilizeCooldown?: number;
    canStabilize?: boolean;
}

export interface MarketSummary {
    stage: number;
    brands: number;
    workers: number;
    locations: number;
    income: number;
    profit: number;
    reports: number;
    profitable: number;
    unprofitable: number;
    sectors: { sector: number; workers: number; listed: number; margin?: number; change?: number }[];
    leaders: { id: string; name: string; workers: number }[];
    warnings: { id: string; name: string; profit: number }[];
    clues?: EconomyClue[];
}
type EconomyClue = { kind: "supply"; sector: number; product: string; gap: number }
    | { kind: "workforce"; workers: number; jobs: number }
    | { kind: "tax"; sector: number; tax: number; margin: number };
type SectorLabel = { name: string; color: string; canList?: boolean };
interface StockHistoryData { id: string; periodsPerYear: number; points: HistoryPoint[] }

const group = "cityStockMarket";
const chaosReceiptBinding = bindValue(group, "chaosReceipt", "");
const monthScale = 1024;
const indexBinding = bindJsonValue<GrowthData>(group, "indexChart", {
    range: 0, valid: false, baseline: false, latest: 0, listed: 0, periodsPerYear: 12, points: []
});
const monthlyBinding = bindJsonValue<StockHistoryData>(group, "monthlyChart", { id: "", periodsPerYear: 12, points: [] });
const indexValue = (value: number) => (value / 100).toFixed(2).replace(/\B(?=(\d{3})+\.)/g, ",");
const monthNames = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
export const labelMonth = (t: MarketText, key: number) => {
    const year = Math.floor(key / monthScale);
    const month = key % monthScale;
    return t("{0} 年 {1} 月", "{2} {0}", year, month, monthNames[month - 1] ?? month);
};
const gameNumber = (value: number) => String(value).replace(/\B(?=(\d{3})+(?!\d))/g, ",");
const signedPercent = (value?: number) => typeof value === "number" ? `${value > 0 ? "+" : ""}${value.toFixed(2)}%` : "—";
const movementClass = (value?: number) => !value ? "" : value > 0 ? "csm-up" : "csm-down";

export function TimeRangeSwitch({ history, change }: { history: boolean; change: (history: boolean) => void }) {
    const t = useMarketText();
    return <div className="csm-time-range csm-segmented" role="group" aria-label={t("走势时间范围", "Chart time range")}>
        <button className="csm-button csm-segment" type="button" aria-pressed={!history} onClick={() => change(false)}>{t("近期", "Recent")}</button>
        <button className="csm-button csm-segment" type="button" aria-pressed={history} onClick={() => change(true)}>{t("历史", "History")}</button>
    </div>;
}

type MarketOverviewProps = {
    sectors: SectorLabel[];
    formatCash: (amount: number) => string;
    formatCompactCash: (amount: number) => string;
    openListing: (id: string) => void;
    openIndustry: (sector: number, product?: string) => void;
    openIndustries?: () => void;
    getProductName: (product: string) => string;
};

export function stageLabel(t: MarketText, stage: number) {
    return [
        t("筹备期", "Preparing"),
        t("初创市场", "Emerging market"),
        t("成长城市", "Growing market"),
        t("大都市交易所", "Metro exchange"),
        t("超级金融中心", "Global financial hub")
    ][stage] ?? t("筹备期", "Preparing");
}

export function sentimentDriverMeta(t: MarketText, driver?: number): { label: string; tone?: "rise" | "fall" } {
    switch (driver) {
        case 1: return { label: t("城市综指走强", "City index rising"), tone: "rise" };
        case 2: return { label: t("城市综指回落", "City index slipping"), tone: "fall" };
        case 3: return { label: t("企业盈利面良好", "Broad business profits"), tone: "rise" };
        case 4: return { label: t("多家企业亏损", "Widespread losses"), tone: "fall" };
        case 5: return { label: t("减税/注资提振", "Tax cuts or funding"), tone: "rise" };
        case 6: return { label: t("加税压制预期", "Tax hikes"), tone: "fall" };
        case 7: return { label: t("火灾/水电冲击", "Fires or outages"), tone: "fall" };
        case 8: return { label: t("杠杆强平避险", "Margin liquidations"), tone: "fall" };
        case 9: return { label: t("高位泡沫回调", "Bubble burst"), tone: "fall" };
        case 10: return { label: t("恐慌出清回暖", "Panic rebound"), tone: "rise" };
        case 11: return { label: t("财政化债减负", "Municipal debt reduced"), tone: "rise" };
        case 12: return { label: t("市政高负债承压", "High municipal debt"), tone: "fall" };
        case 13: return { label: t("企业业绩超预期", "Earnings beat"), tone: "rise" };
        case 14: return { label: t("企业业绩爆雷", "Earnings miss"), tone: "fall" };
        case 15: return { label: t("轧空行情带动", "Short squeeze rally"), tone: "rise" };
        case 16: return { label: t("内幕监管调查", "Insider scrutiny"), tone: "fall" };
        default: return { label: t("盘面温和震荡", "Calm trading") };
    }
}

export function sentimentDriverText(t: MarketText, driver?: number) {
    return sentimentDriverMeta(t, driver).label;
}

export function sentimentBandMeta(t: MarketText, band: number): { label: string; tone?: "loss" | "fall" | "rise" | "warning" } {
    switch (band) {
        case 0: return { label: t("极度恐慌", "Extreme panic"), tone: "loss" };
        case 1: return { label: t("悲观承压", "Bearish"), tone: "fall" };
        case 3: return { label: t("乐观躁动", "Bullish"), tone: "rise" };
        case 4: return { label: t("狂热泡沫", "Euphoric bubble"), tone: "warning" };
        default: return { label: t("冷静观望", "Neutral") };
    }
}

export function MarketIndexPanel({ title, summary, sentiment, ...overviewProps }: MarketOverviewProps & { title: string; summary?: MarketSummary; sentiment?: SentimentState }) {
    const t = useMarketText();
    const [history, setHistory] = useState(false);
    const range = history ? 2 : 1;
    const data = useJsonValue(indexBinding);
    useEffect(() => {
        trigger(group, "selectIndexRange", range);
        return () => { trigger(group, "selectIndexRange", 0); };
    }, [range]);

    const ready = data.range === range;
    const change = data.change;
    const progress = data.progress;
    const stage = summary ? stageLabel(t, summary.stage) : t("正在汇总", "Summarizing");
    const breakdown = data.breakdown;
    const scoreDescription = breakdown
        ? t("{0} · 规模分 {1} × 经营质量 {2}（利润率 {3} · 在岗率 {4}% · 盈利广度 {5}%）", "{0} · Scale {1} × Business quality {2} (margin {3} · staffing {4}% · profitable share {5}%)", stage, gameNumber(Math.round(breakdown.scale)), breakdown.quality.toFixed(2), signedPercent(breakdown.margin * 100), Math.round(breakdown.utilization * 100), Math.round(breakdown.breadth * 100))
        : t("{0} · 综合评分（规模体量 × 经营质量）", "{0} · Composite score (scale × business quality)", stage);
    return <section className="csm-index" aria-label={t("城市综指", "City index")}>
        <div className="csm-index-heading">
            <div className="csm-index-explanation">
                <h2>{title}</h2>
                <span>{scoreDescription}</span>
            </div>
            <div className="csm-index-number">
                <strong>{data.latest > 0 ? indexValue(data.latest) : "—"}</strong>
                <div className="csm-index-number-details">
                    <small className={movementClass(change)}>{data.firstScoreAfterLoad ? t("本次读档首个评分", "First score since load") : t("较上次采样 {0}", "Vs. previous sample {0}", signedPercent(change))}</small>
                    <small>{t("上市 {0} 只", "Listed {0}", data.listed)}</small>
                </div>
            </div>
        </div>
        {ready && !data.valid && <p className="csm-index-status csm-feedback-warn" role="status">
            {data.baseline ? t("当前样本不足，显示上次有效点位。", "Insufficient current data. Showing the last valid score.") : progress
                ? t("建基进度 · 在岗 {0}/{1} · 营业点 {2}/{3} · 有效利润点 {4}/{5}", "Index setup · Staff {0}/{1} · Locations {2}/{3} · Profit samples {4}/{5}", progress.workers, progress.minWorkers, progress.locations, progress.minLocations, progress.reporting, progress.minReporting)
                : t("等待首个有效经营样本。", "Waiting for the first valid business sample.")}
        </p>}
        {sentiment && <section className="csm-sentiment-panel csm-surface" aria-label={t("全城情绪与阶段", "City sentiment and stage")}>
            <div className="csm-sentiment-head">
                <div className="csm-sentiment-title">
                    <span>{t("全城市场情绪", "City market sentiment")}</span>
                    <span className="csm-badge" data-tone={sentimentBandMeta(t, sentiment.band).tone}>
                        {`${sentimentBandMeta(t, sentiment.band).label} · ${Math.round(sentiment.score)}`}
                    </span>
                </div>
                <small>{t("估值情绪乘数 ×{0} · {1}", "Sentiment multiplier ×{0} · {1}", sentiment.fairMultiplier.toFixed(2), stageLabel(t, sentiment.stage))}</small>
            </div>
            <div className="csm-sentiment-track" aria-hidden="true">
                <div className="csm-sentiment-fill" style={{ width: `${Math.max(2, Math.min(100, sentiment.score))}%` }} />
            </div>
            <div className="csm-sentiment-factors" role="group" aria-label={t("情绪主因", "Sentiment drivers")}>
                <Tooltip tooltip={t("有利因素显示为涨势色，不利因素显示为跌势色。扩建提振盈利、减税或向企业注资可拉升情绪；断电火灾与强平会压低情绪。",
                    "Positive factors use the up-trend color; negative factors use the down-trend color. Profitable growth, tax cuts, or funding lift mood; outages, fires & liquidations weigh it down.")}>
                    <span className="csm-sentiment-factors-label">{t("情绪主因", "Sentiment drivers")}</span>
                </Tooltip>
                {(sentiment.drivers && sentiment.drivers.length > 0 ? sentiment.drivers : [sentiment.driver ?? 0]).map(code => {
                    const meta = sentimentDriverMeta(t, code);
                    return <span key={code} className="csm-badge" data-tone={meta.tone}>{meta.label}</span>;
                })}
            </div>
            {sentiment.stage < 4 && (sentiment.nextPop > 0 || sentiment.nextWorkers > 0) && <small className="csm-sentiment-next">
                {sentiment.stage === 0
                    ? t("达到建基门槛（100 在岗）后自动开启初创市场", "Unlocks Emerging market once city reaches 100 staff baseline")
                    : t("下一阶段目标：人口 {0}（当前 {1}）· 在岗 {2} · 上市 {3} 只",
                        "Next tier target: {0} pop (now {1}) · {2} staff · {3} listed",
                        gameNumber(sentiment.nextPop), gameNumber(sentiment.stagePop), gameNumber(sentiment.nextWorkers), sentiment.nextListed)}
            </small>}
            {sentiment.finite && sentiment.stage >= 1 && sentiment.stabilizeCost !== undefined && (
                <StabilizeMarketControl sentiment={sentiment} formatCompactCash={overviewProps.formatCompactCash} />
            )}
        </section>}
        <HistoryChart key={range} title={history ? t("月度综指", "Monthly index") : t("近期综指", "Recent index")} points={ready ? data.points : []}
            periodsPerYear={data.periodsPerYear} monthly={history} format={indexValue}
            emptyText={!ready ? t("正在读取综指…", "Reading city index…") : history ? t("等待首个月份结算。", "Waiting for the first monthly settlement.") : t("等待有效经营数据。", "Waiting for valid business data.")}
            controls={<TimeRangeSwitch history={history} change={setHistory} />} />
        {summary && <MarketOverview data={summary} {...overviewProps} />}
    </section>;
}

function StabilizeMarketControl({ sentiment, formatCompactCash }: {
    sentiment: SentimentState;
    formatCompactCash: (wholeEuros: number) => string;
}) {
    const t = useMarketText();
    const receipt = useValue(chaosReceiptBinding) || "";
    const [request, setRequest] = useState(0);
    const hasReceipt = request !== 0 && receipt.startsWith(request + "|");
    const busy = request !== 0 && !hasReceipt;
    useEffect(() => {
        if (!busy) return;
        const timer = window.setTimeout(() => setRequest(0), 6000);
        return () => window.clearTimeout(timer);
    }, [busy, request]);

    const costWhole = Math.round((sentiment.stabilizeCost ?? 0) / 100);
    const cooldown = sentiment.stabilizeCooldown ?? 0;
    const statusText = hasReceipt ? receipt.slice(receipt.indexOf("|") + 1)
        : cooldown > 0 ? t("平准冷却中 · 剩余 {0} 轮", "On cooldown ({0} samples left)", cooldown)
        : sentiment.score >= 65 ? t("情绪偏暖（≥65），暂无需财政托市", "Mood is calm (≥65); no intervention needed")
        : t("动用市财政一次性救市，将恐慌情绪回拉（上限 65）", "Deploy city treasury once to steady panic mood (caps at 65)");

    return <div className="csm-sentiment-stabilize">
        <Tooltip tooltip={t("将大城闲置市财政投入平准稳市：当市场情绪低于 65 时，立刻回补至多 16 点情绪（上限 65）并兜底回升负向冲击，冷却 16 轮。",
            "Late-game treasury sink: when sentiment is below 65, spend municipal cash to lift mood up to +16 pts (cap 65) and cushion negative shocks; 16-sample cooldown.")}>
            <button className="csm-button csm-ghost csm-ghost-outlined" type="button" disabled={busy || !sentiment.canStabilize}
                onClick={() => {
                    const nextReq = nextFinanceRequest();
                    setRequest(nextReq);
                    trigger(group, "chaosOrder", "", 0, 0, "9:" + nextReq);
                }}>
                {busy ? t("正在拨付…", "Deploying…") : t("平准托市（市财政 {0}）", "Stabilize market ({0})", formatCompactCash(costWhole))}
            </button>
        </Tooltip>
        <small className={hasReceipt ? "csm-feedback-ok" : undefined}>{statusText}</small>
    </div>;
}

function MarketOverview({ data, sectors, formatCash, formatCompactCash, openListing, openIndustry, openIndustries, getProductName }: MarketOverviewProps & { data: MarketSummary }) {
    const t = useMarketText();
    const metrics = [
        [t("监测品牌", "Tracked brands"), gameNumber(data.brands)], [t("营业点", "Locations"), gameNumber(data.locations)], [t("在岗", "Staff"), gameNumber(data.workers)],
        [t("预计日营收", "Est. daily revenue"), data.reports ? formatCompactCash(data.income) : "—", data.reports ? formatCash(data.income) : undefined],
        [t("预计日利润", "Est. daily profit"), data.reports ? formatCompactCash(data.profit) : "—", data.reports ? formatCash(data.profit) : undefined,
            data.reports ? movementClass(data.profit) : undefined],
        [t("上市盈亏", "Listing results"), t("盈 {0} 家 · 亏 {1} 家", "Profit {0} · Loss {1}", data.profitable, data.unprofitable)]
    ];
    return <section className="csm-market-overview" aria-label={t("全市经营概况", "City business overview")}>
        <dl className="csm-market-metrics csm-stat-group">
            {metrics.map(([label, value, fullValue, tone]) => <div key={label}><dt>{label}</dt><dd className={tone} title={fullValue ?? value}>{value}</dd></div>)}
        </dl>
        {data.clues && (data.clues.length > 0 || data.stage > 0) && <div className="csm-economy-clues" aria-label={t("经营线索", "Economic signals")}>
            {data.clues.length === 0 && <span className="csm-badge">{t("暂无明显经营线索", "No notable signals")}</span>}
            {data.clues.map(clue => {
                if (clue.kind === "workforce") return <span className="csm-badge" data-tone="warning" key={clue.kind}
                    title={t("全市非仓储在岗 {0} / {1} 岗位。可检查本地劳动力、通勤与岗位所需教育。", "Non-warehouse businesses employ {0} people in {1} jobs. Check local labor supply, transport and education requirements.", gameNumber(clue.workers), gameNumber(clue.jobs))}>
                    {t("用工偏紧 · 在岗率 {0}%", "Staffing pressure · Fill rate {0}%", Math.round(100 * clue.workers / clue.jobs))}</span>;
                if (clue.kind === "tax") return <button className="csm-badge" data-tone="loss" key={clue.kind} type="button" onClick={() => openIndustry(clue.sector)}
                    title={t("该板块有税率和利润样本的上市股，平均税率 {0}%，平均利润率 {1}。", "Listed businesses with tax and profit samples average {0}% tax and {1} margin.", clue.tax.toFixed(1), signedPercent(clue.margin * 100))}>
                    {t("{0} · 均税 {1}%｜亏损", "{0} · Avg. tax {1}% · Loss", sectors[clue.sector]?.name ?? t("板块", "Sector"), clue.tax.toFixed(1))}</button>;
                return <button className="csm-badge" data-tone="gap" key={clue.kind} type="button" onClick={() => openIndustry(clue.sector, clue.product)}
                    title={t("本地产量低于消耗 {0}%，可查看细分行业的生产与消耗。部分缺口可能由进口补足。", "Local production is {0}% below consumption. Review product supply and demand. Imports may cover part of the shortfall.", Math.round(clue.gap * 100))}>
                    {t("本地供给缺口 · {0} {1}%", "Local supply gap · {0} {1}%", getProductName(clue.product), Math.round(clue.gap * 100))}</button>;
            })}
        </div>}
        <div className="csm-market-summary-grid">
            <div className="csm-market-sectors csm-surface">
                <div className="csm-section-head">
                    <h3>{t("板块景气", "Sector performance")}</h3>
                    {openIndustries && <button className="csm-subsector-entry csm-button csm-ghost" type="button" onClick={openIndustries}>
                        {t("细分板块", "Industries")}<i aria-hidden="true" />
                    </button>}
                </div>
                <div role="table" aria-label={t("板块景气统计", "Sector performance table")}>
                    <div role="row" className="csm-market-sector-row csm-market-sector-heading csm-table-head">
                        <span role="columnheader">{t("板块", "Sector")}</span><span role="columnheader">{t("在岗占比", "Share of staff")}</span><span role="columnheader">{t("上市", "Listed")}</span>
                        <span role="columnheader">{t("平均利润率", "Avg. margin")}</span><span role="columnheader">{t("周期涨跌", "Period change")}</span>
                    </div>
                    {data.sectors.map(row => {
                        const sector = sectors[row.sector];
                        if (!sector || sector.canList === false) return null;
                        const share = data.workers > 0 ? 100 * row.workers / data.workers : 0;
                        return <div role="row" key={row.sector} className="csm-market-sector-row csm-table-row">
                            <span role="rowheader"><i className="csm-dot" style={{ backgroundColor: sector.color }} /><span>{sector.name}</span></span>
                            <div role="cell"><span>{share.toFixed(1)}%</span><div className="csm-sector-bar" aria-hidden="true"><i style={{ width: `${share}%`, backgroundColor: sector.color }} /></div></div>
                            <span role="cell">{row.listed}</span><span role="cell" className={movementClass(row.margin)}>{signedPercent(row.margin)}</span>
                            <span role="cell" className={movementClass(row.change)}>{signedPercent(row.change)}</span>
                        </div>;
                    })}
                </div>
            </div>
            <div className="csm-market-focus csm-surface">
                <h3>{t("在岗规模前三", "Top 3 by staff")}</h3>
                {data.leaders.length ? data.leaders.map(item => <button className="csm-table-row" type="button" key={item.id} onClick={() => openListing(item.id)}>
                    <span title={item.name}>{item.name}</span><strong>{t("{0} 人", "{0} staff", gameNumber(item.workers))}</strong></button>) : <small>{t("等待首批品牌上市", "Waiting for initial listings")}</small>}
                <h3 className="csm-market-focus-divider">{t("亏损预警", "Loss alerts")}</h3>
                {data.warnings.length ? data.warnings.map(item => <button className="csm-table-row" type="button" key={item.id} onClick={() => openListing(item.id)}>
                    <span title={item.name}>{item.name}</span><strong className="csm-badge csm-number" data-tone="loss" title={formatCash(item.profit)}>{formatCompactCash(item.profit)}</strong></button>) : <small>{t("当前暂无亏损预警", "No current loss alerts")}</small>}
            </div>
        </div>
    </section>;
}

export function MonthlyStockChart({ id, format, controls }: { id: string; format: (value: number) => string; controls: React.ReactNode }) {
    const t = useMarketText();
    const data = useJsonValue(monthlyBinding);
    useEffect(() => {
        trigger(group, "selectMonthlyChart", id);
        return () => { trigger(group, "selectMonthlyChart", ""); };
    }, [id]);
    const ready = data.id === id;
    return <HistoryChart title={t("月度股价", "Monthly stock price")} points={ready ? data.points : []} periodsPerYear={data.periodsPerYear} monthly
        format={format} emptyText={ready ? t("等待首个月份结算。", "Waiting for the first monthly settlement.") : t("正在读取月度股价…", "Loading monthly prices…")} controls={controls} />;
}

function HistoryChart({ title, points, periodsPerYear, monthly, format, emptyText, controls }: {
    title: string; points: HistoryPoint[]; periodsPerYear: number; monthly: boolean;
    format: (value: number) => string; emptyText: string; controls: React.ReactNode;
}) {
    const t = useMarketText();
    const [hover, setHover] = useState<number | null>(null);
    const current = points[hover ?? points.length - 1] ?? points[points.length - 1];
    const first = points[0];
    const last = points[points.length - 1];
    const width = 560;
    const height = 144;
    const values = points.map(point => point[1]);
    const high = Math.max(...values);
    const low = Math.min(...values);
    const padding = Math.max((high - low) * .10, 25);
    const top = high + padding;
    const bottom = Math.max(0, low - padding);
    const steps = [top, (top + bottom) / 2, bottom];
    const periods = Math.max(periodsPerYear, ...points.map(point => point[0] % monthScale));
    const ordinal = (key: number) => Math.floor(key / monthScale) * periods + key % monthScale;
    const offsets = monthly && first ? points.map(point => ordinal(point[0]) - ordinal(first[0])) : points.map((_, i) => i);
    const span = offsets[offsets.length - 1] ?? 0;
    const x = (i: number) => span > 0 ? 8 + offsets[i] * (width - 16) / span : width / 2;
    const y = (value: number) => 8 + (top - value) * (height - 16) / (top - bottom);
    const gapAt = (i: number) => monthly && offsets[i] - offsets[i - 1] > 1;
    const path = points.map((point, i) => `${i === 0 || gapAt(i) ? "M" : "L"}${x(i)} ${y(point[1])}`).join(" ");
    const selected = hover ?? points.length - 1;

    return <figure className="csm-chart csm-history-chart" aria-label={title} onMouseLeave={() => setHover(null)}>
        <div className="csm-chart-head csm-history-head"><strong>{title}</strong>{controls}</div>
        {!current ? <div className="csm-chart-empty">{emptyText}</div> : <>
            <div className="csm-history-reading">
                <span>{labelMonth(t, current[0])}</span><strong>{format(current[1])}</strong>
                {current[2] !== undefined && <span>{t("上市 ", "Listed ")}{current[2]}{t(" 只", " stocks")}</span>}
            </div>
            <div className="csm-chart-body">
                <svg viewBox={`0 0 ${width} ${height}`} preserveAspectRatio="none" aria-hidden="true">
                    {steps.map(value => <line key={value} className="csm-grid-line" x1="0" x2={width} y1={y(value)} y2={y(value)} />)}
                    <path className="csm-history-line" d={path} fill="none" vectorEffect="non-scaling-stroke" />
                    {points.map((point, i) => {
                        const solo = (i === 0 || gapAt(i)) && (i === points.length - 1 || gapAt(i + 1));
                        const left = i === 0 ? 0 : (x(i - 1) + x(i)) / 2;
                        const right = i === points.length - 1 ? width : (x(i) + x(i + 1)) / 2;
                        return <g key={i} onMouseEnter={() => setHover(i)}>
                            {(i === selected || solo) && <circle className="csm-history-dot" cx={x(i)} cy={y(point[1])} r={i === selected ? 3.5 : 2.5} />}
                            <rect x={left} y="0" width={right - left} height={height} fill="transparent" />
                        </g>;
                    })}
                </svg>
                <div className="csm-axis">{steps.map(value => <span key={value}>{format(Math.round(value))}</span>)}</div>
            </div>
            <figcaption><span>{labelMonth(t, first[0])}</span><span>{labelMonth(t, last[0])}</span></figcaption>
        </>}
    </figure>;
}
