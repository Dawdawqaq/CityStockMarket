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
    close: () => void;
}

export const industryKey = (sector: number, product: string) => `${sector}:${product}`;

export function IndustryDirectory({ industries, listings, production, sectors, watched, initiallyWatched, getProductName,
    formatCount, formatChange, openIndustry, setWatched, close }: Props) {
    const t = useMarketText();
    const [sector, setSector] = useState(-1);
    const [search, setSearch] = useState("");
    const [onlyWatched, setOnlyWatched] = useState(initiallyWatched);
    const [ascending, setAscending] = useState(false);
    const marketData = useMemo(() => {
        const byIndustry = new Map<string, { totalChange: number; quotes: number; profit: number; reports: number; warning: boolean }>();
        for (const listing of listings) {
            const key = industryKey(listing.sector, listing.product);
            let totals = byIndustry.get(key);
            if (!totals) {
                totals = { totalChange: 0, quotes: 0, profit: 0, reports: 0, warning: false };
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
            totals.warning ||= listing.delistingWarning === true;
        }
        const shortages = new Set(production.filter(row => row.consumption > 0 && row.production <= row.consumption * .8).map(row => row.product));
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
        const status = totals?.warning ? t("清算预警", "Liquidation warning")
            : totals && totals.reports > 0 && totals.profit < 0 ? t("上市样本合计亏损", "Listed sample loss")
            : marketData.shortages.has(row.product) ? t("全市资源缺口", "Citywide resource gap") : "";
        return [{ row, key, name, change, status }];
    }).sort((a, b) => {
        if (a.change === null && b.change !== null) return 1;
        if (a.change !== null && b.change === null) return -1;
        const changeOrder = a.change !== null && b.change !== null ? (ascending ? a.change - b.change : b.change - a.change) : 0;
        return changeOrder || a.row.sector - b.row.sector || a.name.localeCompare(b.name);
    });

    return <section className="csm-subsector" aria-label={t("全部细分", "All industries")}>
        <div className="csm-subsector-heading">
            <h2>{t("全部细分", "All industries")}</h2>
            <button type="button" onClick={close}>{t("返回行情", "Back to market")}</button>
        </div>
        <div className="csm-subsector-filters">
            <button type="button" aria-pressed={sector === -1} onClick={() => setSector(-1)}>{t("全部", "All")}</button>
            {sectors.map((item, index) => item.canList !== false && <button key={index} type="button"
                aria-pressed={sector === index} onClick={() => setSector(index)}>
                <i className="csm-dot" style={{ backgroundColor: item.color }} />{item.name}
            </button>)}
            <input type="text" value={search} onChange={event => setSearch(event.target.value)}
                aria-label={t("搜索细分", "Search industries")} placeholder={t("搜索细分", "Search industries")} />
            <button type="button" aria-pressed={onlyWatched} onClick={() => setOnlyWatched(value => !value)}>
                {t("仅看已关注", "Watched only")}
            </button>
        </div>
        <div className="csm-subsector-line csm-subsector-labels">
            <div className="csm-subsector-columns">
                <span>{t("细分行业", "Industry")}</span>
                <span>{t("上市 / 经营品牌", "Listed / local brands")}</span>
                <span>{t("在岗", "Employees")}</span>
                <button type="button" onClick={() => setAscending(value => !value)}
                    aria-label={ascending ? t("周期涨跌，当前升序", "Period change, ascending") : t("周期涨跌，当前降序", "Period change, descending")}
                    title={t("交易中个股的平均周期涨跌", "Mean period change of trading stocks")}>
                    {`${t("周期涨跌", "Period change")} ${ascending ? "↑" : "↓"}`}
                </button>
                <span>{t("状态", "Status")}</span>
            </div>
            <span className="csm-subsector-watch">{t("关注", "Watch")}</span>
        </div>
        <div className="csm-subsector-scroll">
            {rows.map(({ row, key, name, change, status }) => {
                const favorite = watched.has(key);
                const watchLabel = favorite ? t("取消关注 {0}", "Stop watching {0}", name) : t("关注 {0}", "Watch {0}", name);
                return <div key={key} className="csm-subsector-line">
                    <button className="csm-subsector-columns" type="button" onClick={() => openIndustry(row.sector, row.product)}>
                        <span className="csm-subsector-name">
                            <i className="csm-dot" style={{ backgroundColor: sectors[row.sector].color }} />
                            <strong>{name}</strong>
                            <small>{sectors[row.sector].name}</small>
                        </span>
                        <span>{`${formatCount(row.listedBrands)} / ${formatCount(row.localBrands)}`}</span>
                        <span>{formatCount(row.workers)}</span>
                        <span className={change === null || change === 0 ? "" : change > 0 ? "csm-up" : "csm-down"}>
                            {change === null ? "—" : formatChange(change)}
                        </span>
                        <span title={status}>{status || "—"}</span>
                    </button>
                    <button className="csm-subsector-watch" type="button" aria-pressed={favorite}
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
    </section>;
}
