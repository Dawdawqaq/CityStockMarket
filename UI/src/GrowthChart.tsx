import React, { useEffect, useState } from "react";
import { trigger } from "cs2/api";
import { bindJsonValue, useJsonValue } from "./jsonBinding";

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
const monthScale = 1024;
const indexBinding = bindJsonValue<GrowthData>(group, "indexChart", {
    range: 0, valid: false, baseline: false, latest: 0, listed: 0, periodsPerYear: 12, points: []
});
const monthlyBinding = bindJsonValue<StockHistoryData>(group, "monthlyChart", { id: "", periodsPerYear: 12, points: [] });
const indexValue = (value: number) => (value / 100).toFixed(2).replace(/\B(?=(\d{3})+\.)/g, ",");
export const labelMonth = (key: number) => `${Math.floor(key / monthScale)} 年 ${key % monthScale} 月`;
const gameNumber = (value: number) => String(value).replace(/\B(?=(\d{3})+(?!\d))/g, ",");
const signedPercent = (value?: number) => typeof value === "number" ? `${value > 0 ? "+" : ""}${value.toFixed(2)}%` : "—";
const movementClass = (value?: number) => !value ? "" : value > 0 ? "csm-up" : "csm-down";

export function TimeRangeSwitch({ history, change }: { history: boolean; change: (history: boolean) => void }) {
    return <div className="csm-time-range" role="group" aria-label="走势时间范围">
        <button type="button" aria-pressed={!history} onClick={() => change(false)}>近期</button>
        <button type="button" aria-pressed={history} onClick={() => change(true)}>历史</button>
    </div>;
}

type MarketOverviewProps = {
    sectors: SectorLabel[];
    formatCash: (amount: number) => string;
    formatCompactCash: (amount: number) => string;
    openListing: (id: string) => void;
    openIndustry: (sector: number, product?: string) => void;
    getProductName: (product: string) => string;
};

export function MarketIndexPanel({ title, summary, ...overviewProps }: MarketOverviewProps & { title: string; summary?: MarketSummary }) {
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
    const stage = summary ? ["筹备期", "成长市场", "成熟金融中心"][summary.stage] : "正在汇总";
    const breakdown = data.breakdown;
    const scoreDescription = breakdown
        ? `${stage} · 规模分\u00a0${gameNumber(Math.round(breakdown.scale))} × 经营质量\u00a0${breakdown.quality.toFixed(2)}（利润率\u00a0${signedPercent(breakdown.margin * 100)} · 在岗率\u00a0${Math.round(breakdown.utilization * 100)}% · 盈利广度\u00a0${Math.round(breakdown.breadth * 100)}%）`
        : `${stage} · 综合评分（规模体量 × 经营质量）`;
    return <section className="csm-index" aria-label="城市综指">
        <div className="csm-index-heading">
            <div className="csm-index-explanation">
                <h2>{title}</h2>
                <span>{scoreDescription}</span>
            </div>
            <div className="csm-index-number">
                <strong>{data.latest > 0 ? indexValue(data.latest) : "—"}</strong>
                <div className="csm-index-number-details">
                    <small className={movementClass(change)}>{data.firstScoreAfterLoad ? "本次读档首个评分" : `较上次采样\u00a0${signedPercent(change)}`}</small>
                    <small>{`上市\u00a0${data.listed}\u00a0只`}</small>
                </div>
            </div>
        </div>
        {ready && !data.valid && <p className="csm-index-status" role="status">
            {data.baseline ? "当前样本不足，显示上次有效点位。" : progress
                ? `建基进度 · 在岗 ${progress.workers}/${progress.minWorkers} · 营业点 ${progress.locations}/${progress.minLocations} · 有效利润点 ${progress.reporting}/${progress.minReporting}`
                : "等待首个有效经营样本。"}
        </p>}
        {summary && <MarketOverview data={summary} {...overviewProps} />}
        <HistoryChart key={range} title={history ? "月度综指" : "近期综指"} points={ready ? data.points : []}
            periodsPerYear={data.periodsPerYear} monthly={history} format={indexValue}
            emptyText={!ready ? "正在读取综指…" : history ? "等待首个月份结算。" : "等待有效经营数据。"}
            controls={<TimeRangeSwitch history={history} change={setHistory} />} />
    </section>;
}

function MarketOverview({ data, sectors, formatCash, formatCompactCash, openListing, openIndustry, getProductName }: MarketOverviewProps & { data: MarketSummary }) {
    const metrics = [
        ["监测品牌", gameNumber(data.brands)], ["营业点", gameNumber(data.locations)], ["在岗", gameNumber(data.workers)],
        ["预计日营收", data.reports ? formatCompactCash(data.income) : "—", data.reports ? formatCash(data.income) : undefined],
        ["预计日利润", data.reports ? formatCompactCash(data.profit) : "—", data.reports ? formatCash(data.profit) : undefined,
            data.reports ? movementClass(data.profit) : undefined],
        ["上市盈亏", `盈 ${data.profitable} 家 · 亏 ${data.unprofitable} 家`]
    ];
    return <section className="csm-market-overview" aria-label="全市经营概况">
        <dl className="csm-market-metrics">
            {metrics.map(([label, value, fullValue, tone]) => <div key={label}><dt>{label}</dt><dd className={tone} title={fullValue ?? value}>{value}</dd></div>)}
        </dl>
        {data.clues && (data.clues.length > 0 || data.stage > 0) && <div className="csm-economy-clues" aria-label="经营线索">
            {data.clues.length === 0 && <span>暂无明显经营线索</span>}
            {data.clues.map(clue => {
                if (clue.kind === "workforce") return <span key={clue.kind}
                    title={`全市非仓储在岗 ${gameNumber(clue.workers)} / ${gameNumber(clue.jobs)} 岗位。可检查本地劳动力、通勤与岗位所需教育。`}>
                    {`用工偏紧 · 在岗率\u00a0${Math.round(100 * clue.workers / clue.jobs)}%`}</span>;
                if (clue.kind === "tax") return <button key={clue.kind} type="button" onClick={() => openIndustry(clue.sector)}
                    title={`该板块有税率和利润样本的上市股，平均税率 ${clue.tax.toFixed(1)}%，平均利润率 ${signedPercent(clue.margin * 100)}。`}>
                    {`${sectors[clue.sector]?.name ?? "板块"} · 均税\u00a0${clue.tax.toFixed(1)}%｜亏损`}</button>;
                return <button key={clue.kind} type="button" onClick={() => openIndustry(clue.sector, clue.product)}
                    title={`本地产量低于消耗 ${Math.round(clue.gap * 100)}%，可查看细分行业的生产与消耗。部分缺口可能由进口补足。`}>
                    {`本地供给缺口 · ${getProductName(clue.product)}\u00a0${Math.round(clue.gap * 100)}%`}</button>;
            })}
        </div>}
        <div className="csm-market-summary-grid">
            <div className="csm-market-sectors">
                <h3>板块景气</h3>
                <div role="table" aria-label="板块景气统计">
                    <div role="row" className="csm-market-sector-row csm-market-sector-heading">
                        <span role="columnheader">板块</span><span role="columnheader">在岗占比</span><span role="columnheader">上市</span>
                        <span role="columnheader">平均利润率</span><span role="columnheader">周期涨跌</span>
                    </div>
                    {data.sectors.map(row => {
                        const sector = sectors[row.sector];
                        if (!sector || sector.canList === false) return null;
                        const share = data.workers > 0 ? 100 * row.workers / data.workers : 0;
                        return <div role="row" key={row.sector} className="csm-market-sector-row">
                            <span role="rowheader"><i className="csm-dot" style={{ backgroundColor: sector.color }} /><span>{sector.name}</span></span>
                            <div role="cell"><span>{share.toFixed(1)}%</span><div className="csm-sector-bar" aria-hidden="true"><i style={{ width: `${share}%`, backgroundColor: sector.color }} /></div></div>
                            <span role="cell">{row.listed}</span><span role="cell" className={movementClass(row.margin)}>{signedPercent(row.margin)}</span>
                            <span role="cell" className={movementClass(row.change)}>{signedPercent(row.change)}</span>
                        </div>;
                    })}
                </div>
            </div>
            <div className="csm-market-focus">
                <h3>在岗规模前三</h3>
                {data.leaders.length ? data.leaders.map(item => <button type="button" key={item.id} onClick={() => openListing(item.id)}>
                    <span title={item.name}>{item.name}</span><strong>{`${gameNumber(item.workers)}\u00a0人`}</strong></button>) : <small>等待首批品牌上市</small>}
                <h3>亏损预警</h3>
                {data.warnings.length ? data.warnings.map(item => <button type="button" key={item.id} onClick={() => openListing(item.id)}>
                    <span title={item.name}>{item.name}</span><strong className="csm-down" title={formatCash(item.profit)}>{formatCompactCash(item.profit)}</strong></button>) : <small>当前暂无亏损预警</small>}
            </div>
        </div>
    </section>;
}

export function MonthlyStockChart({ id, format, controls }: { id: string; format: (value: number) => string; controls: React.ReactNode }) {
    const data = useJsonValue(monthlyBinding);
    useEffect(() => {
        trigger(group, "selectMonthlyChart", id);
        return () => { trigger(group, "selectMonthlyChart", ""); };
    }, [id]);
    const ready = data.id === id;
    return <HistoryChart title="月度股价" points={ready ? data.points : []} periodsPerYear={data.periodsPerYear} monthly
        format={format} emptyText={ready ? "等待首个月份结算。" : "正在读取月度股价…"} controls={controls} />;
}

function HistoryChart({ title, points, periodsPerYear, monthly, format, emptyText, controls }: {
    title: string; points: HistoryPoint[]; periodsPerYear: number; monthly: boolean;
    format: (value: number) => string; emptyText: string; controls: React.ReactNode;
}) {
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
                <span>{labelMonth(current[0])}</span><strong>{format(current[1])}</strong>
                {current[2] !== undefined && <span>上市 {current[2]} 只</span>}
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
            <figcaption><span>{labelMonth(first[0])}</span><span>{labelMonth(last[0])}</span></figcaption>
        </>}
    </figure>;
}
