import React, { useMemo, useState } from "react";
import { useMarketText } from "./i18n";

interface Subsector {
    sector: number;
    product: string;
    localBrands: number;
    listedBrands: number;
    workers: number;
}

interface Stock {
    sector: number;
    product: string;
    open: number;
    price: number;
    active: boolean;
    reports: number;
    profit: number;
    delistingWarning?: boolean;
}

interface Props {
    industries: Subsector[];
    listings: Stock[];
    production: { product: string; production: number; consumption: number }[];
    sectors: { name: string; color: string; canList?: boolean }[];
    watched: ReadonlySet<string>;
    initiallyWatched: boolean;
    getProductName: (product: string) => string;
    formatCount: (value: number) => string;
    formatChange: (value: number) => string;
    openIndustry: (sector: number, product: string) => void;
    setWatched: (sector: number, product: string, watched: boolean) => void;
}

export const industryKey = (sector: number, product: string) => `${sector}:${product}`;

export function IndustryDirectory({ industries, listings, production, sectors, watched, initiallyWatched, getProductName,
    formatCount, formatChange, openIndustry, setWatched }: Props) {
    const t = useMarketText();
    const [sector, setSector] = useState(-1);
    const [search, setSearch] = useState("");
    const [onlyWatched, setOnlyWatched] = useState(initiallyWatched);
    const [ascending, setAscending] = useState(false);
    const marketData = useMemo(() => {
        const byIndustry = new Map<string, { totalChange: number; quotes: number; profit: number; reports: number; warnings: number }>();
        for (const listing of listings) {
            const key = industryKey(listing.sector, listing.product);
            let totals = byIndustry.get(key);
            if (!totals) {
                totals = { totalChange: 0, quotes: 0, profit: 0, reports: 0, warnings: 0 };
                byIndustry.set(key, totals);
            }
            if (listing.active && listing.open > 0 && listing.price > 0) {
                totals.totalChange += (listing.price / listing.open - 1) * 100;
                totals.quotes++;
            }
            if (listing.reports > 0) {
                totals.profit += listing.profit;
                totals.reports++;
            }
            if (listing.delistingWarning) totals.warnings++;
        }
        const shortages = new Map(production.filter(row => row.consumption > 0 && row.production <= row.consumption * .5)
            .map(row => [row.product, Math.min(100, Math.round((1 - row.production / row.consumption) * 100))]));
        return { byIndustry, shortages };
    }, [listings, production]);
    const query = search.trim().toLowerCase();
    const rows = industries.flatMap(row => {
        if (!row.product || row.product === "*" || !sectors[row.sector] || sectors[row.sector].canList === false ||
            (sector !== -1 && row.sector !== sector)) return [];
        const key = industryKey(row.sector, row.product);
        if (onlyWatched && !watched.has(key)) return [];
        const name = getProductName(row.product);
        const aliases = row.product === "Electronics" ? "芯片 chip semiconductor" : "";
        if (query && !`${name} ${row.product} ${aliases} ${sectors[row.sector].name}`.toLowerCase().includes(query)) return [];
        const totals = marketData.byIndustry.get(key);
        const change = totals && totals.quotes > 0 ? totals.totalChange / totals.quotes : null;
        const warnings = totals?.warnings ?? 0;
        const profit = totals?.profit ?? 0;
        const gap = (row.localBrands > 0 || row.listedBrands > 0) ? marketData.shortages.get(row.product) : undefined;
        const status = warnings > 0 ? { tone: "risk", label: t("{0} 只股有清算风险", "{0} stocks at risk of liquidation", formatCount(warnings)) }
            : profit < 0 ? { tone: "loss", label: t("上市企业合计亏损", "Listed companies in the red") }
            : gap !== undefined ? { tone: "gap", label: t("本地产量缺口 {0}%", "Local supply gap {0}%", gap) } : null;
        return [{ row, key, name, change, status, warnings, profit }];
    }).sort((a, b) => {
        if (a.change === null && b.change !== null) return 1;
        if (a.change !== null && b.change === null) return -1;
        const changeOrder = a.change !== null && b.change !== null ? (ascending ? a.change - b.change : b.change - a.change) : 0;
        return changeOrder || a.row.sector - b.row.sector || a.name.localeCompare(b.name);
    });

    const leader = rows.reduce<(typeof rows)[number] | undefined>((best, row) =>
        row.change !== null && row.change > (best?.change ?? 0) ? row : best, undefined);
    const concern = rows.reduce<(typeof rows)[number] | undefined>((worst, row) =>
        (row.warnings > 0 || row.profit < 0) && (!worst || row.warnings > worst.warnings ||
            (row.warnings === worst.warnings && row.profit < worst.profit)) ? row : worst, undefined);
    const employer = rows.reduce<(typeof rows)[number] | undefined>((largest, row) =>
        row.row.workers > (largest?.row.workers ?? 0) ? row : largest, undefined);
    const highlights = [
        { label: t("领涨细分", "Leading gains"), target: leader, value: leader?.change != null ? formatChange(leader.change) : "", tone: "rise",
            empty: t("暂无上涨细分", "No industries in positive territory") },
        { label: t("经营风险", "Under pressure"), target: concern, value: concern?.status?.label ?? "", tone: concern?.status?.tone,
            empty: t("暂无亏损或清算预警", "No losses or liquidation alerts") },
        { label: t("用工最多", "Largest employer"), target: employer, value: employer ? t("{0} 人在岗", "{0} employed", formatCount(employer.row.workers)) : "",
            empty: t("暂无在岗数据", "No employment data") }
    ];

    return <section className="csm-subsector" aria-label={t("细分板块", "Industries")}>
        <div className="csm-subsector-filters">
            <div className="csm-subsector-sector-chips" role="group" aria-label={t("行业板块筛选", "Sector filters")}>
                <button className="csm-button csm-chip" type="button" aria-pressed={sector === -1} onClick={() => setSector(-1)}>{t("全部", "All")}</button>
                {sectors.map((item, index) => item.canList !== false && <button className="csm-button csm-chip" key={index} type="button"
                    aria-pressed={sector === index} onClick={() => setSector(index)}>
                    <i className="csm-dot" style={{ backgroundColor: item.color }} />{item.name}
                </button>)}
            </div>
            <div className="csm-subsector-tools">
                <input className="csm-input" type="text" value={search} onChange={event => setSearch(event.target.value)}
                    aria-label={t("搜索细分", "Search industries")} placeholder={t("搜索细分行业…", "Search industries…")} />
                <button className="csm-button csm-chip" type="button" aria-pressed={onlyWatched} onClick={() => setOnlyWatched(value => !value)}>
                    {watched.size > 0 ? t("★ 仅看已关注 ({0})", "★ Watched ({0})", watched.size) : t("★ 仅看已关注", "★ Watched only")}
                </button>
            </div>
        </div>
        <div className="csm-subsector-highlights" role="group" aria-label={t("板块速览", "Industry highlights")}>
            {highlights.map(({ label, target, value, tone, empty }) => {
                if (!target) return <div className="csm-subsector-highlight csm-surface" key={label}><small className="csm-stat-caption">{label}</small><span className="csm-subsector-highlight-empty">{empty}</span></div>;
                const category = sectors[target.row.sector];
                return <button className="csm-subsector-highlight csm-surface" type="button" key={label}
                    onClick={() => openIndustry(target.row.sector, target.row.product)}
                    title={`${category.name} · ${target.name} · ${value}`}>
                    <small className="csm-stat-caption">{label}</small>
                    <span className="csm-subsector-highlight-value">
                        <i className="csm-dot" style={{ backgroundColor: category.color }} />
                        <strong>{target.name}</strong>
                        <span className="csm-badge" data-tone={tone}>{value}</span>
                    </span>
                </button>;
            })}
        </div>
        <div className="csm-subsector-table">
            <div className="csm-subsector-line csm-subsector-labels csm-table-head">
                <div className="csm-subsector-columns">
                    <span className="csm-subsector-column-name">{t("细分行业", "Industry")}</span>
                    <span className="csm-subsector-column-brands csm-number">{t("上市 / 经营品牌", "Listed / local brands")}</span>
                    <span className="csm-subsector-column-employment csm-number">{t("在岗", "Employees")}</span>
                    <div className="csm-subsector-column-change csm-number">
                        <button className="csm-table-sort" type="button" onClick={() => setAscending(value => !value)}
                            aria-label={ascending ? t("周期涨跌，当前升序", "Period change, ascending") : t("周期涨跌，当前降序", "Period change, descending")}
                            title={t("交易中个股的平均周期涨跌", "Mean period change of trading stocks")}>
                            {`${t("周期涨跌", "Period change")} ${ascending ? "↑" : "↓"}`}
                        </button>
                    </div>
                    <span className="csm-subsector-column-status">{t("状态", "Status")}</span>
                </div>
                <span className="csm-subsector-watch">{t("关注", "Watch")}</span>
            </div>
            <div className="csm-subsector-scroll">
                {rows.map(({ row, key, name, change, status }) => {
                    const favorite = watched.has(key);
                    const fullName = `${sectors[row.sector].name} · ${name}`;
                    const watchLabel = favorite ? t("取消关注 {0}", "Stop watching {0}", fullName) : t("关注 {0}", "Watch {0}", fullName);
                    const workerShare = employer ? 100 * row.workers / employer.row.workers : 0;
                    const changeTone = change === null || change === 0 ? undefined : change > 0 ? "rise" : "fall";
                    return <div key={key} className="csm-subsector-line csm-table-row">
                        <button className="csm-subsector-columns csm-table-cell" type="button" onClick={() => openIndustry(row.sector, row.product)}>
                            <span className="csm-subsector-name csm-subsector-column-name" title={fullName} aria-label={fullName}>
                                <i className="csm-dot" style={{ backgroundColor: sectors[row.sector].color }} />
                                <strong>{name}</strong>
                                {sector === -1 && <small className="csm-subsector-sector-tag">{sectors[row.sector].name}</small>}
                            </span>
                            <span className="csm-subsector-column-brands csm-number">{`${formatCount(row.listedBrands)} / ${formatCount(row.localBrands)}`}</span>
                            <span className="csm-subsector-employment csm-subsector-column-employment csm-number" title={employer ?
                                t("相当于当前筛选中用工最多细分的 {0}%", "{0}% of the largest industry by employment in this view", Math.round(workerShare)) : undefined}>
                                <span>{formatCount(row.workers)}</span>
                                <span className="csm-subsector-employment-track" aria-hidden="true">
                                    <i style={{ width: `${workerShare}%`, backgroundColor: sectors[row.sector].color }} />
                                </span>
                            </span>
                            <span className="csm-subsector-column-change csm-number">
                                {change === null ? <span className="csm-subsector-muted">—</span> : <span className="csm-badge" data-tone={changeTone}>{formatChange(change)}</span>}
                            </span>
                            <span className="csm-subsector-column-status">
                                {status ? <span className="csm-badge" data-tone={status.tone} title={status.label}>{status.label}</span> : <span className="csm-subsector-muted">—</span>}
                            </span>
                        </button>
                        <button className="csm-subsector-watch csm-button csm-ghost" type="button" aria-pressed={favorite}
                            aria-label={watchLabel} title={watchLabel} onClick={() => setWatched(row.sector, row.product, !favorite)}>
                            {favorite ? "★" : "☆"}
                        </button>
                    </div>;
                })}
                {rows.length === 0 && <div className="csm-subsector-empty">
                    {industries.length === 0 ? t("等待本市企业数据", "Waiting for local business data")
                        : onlyWatched && watched.size === 0 ? t("点击星标关注细分行业", "Select a star to watch an industry")
                        : t("没有符合筛选条件的细分行业", "No industries match these filters")}
                </div>}
            </div>
        </div>
    </section>;
}
