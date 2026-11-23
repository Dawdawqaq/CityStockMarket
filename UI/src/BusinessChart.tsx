import React, { memo, useEffect, useMemo, useState } from "react";
import { trigger } from "cs2/api";
import { useLocalization } from "cs2/l10n";
import { bindJsonValue, useJsonValue } from "./jsonBinding";

interface BusinessProduct {
    sector: number;
    product: string;
    workers: number;
    locations: number;
}

interface BusinessDetail {
    id: string;
    products: BusinessProduct[];
}

interface SectorLabel { name: string; color: string }
interface Arc {
    key: string;
    label: string;
    workers: number;
    locations: number;
    start: number;
    end: number;
    color: string;
    opacity: number;
}

const businessDetail = bindJsonValue<BusinessDetail>("cityStockMarket", "businessDetail", { id: "", products: [] });
const shades = [1, .73, .91, .57];
const viewport = 160;
const center = viewport / 2;

function ringPath(inner: number, outer: number, start: number, end: number) {
    const point = (radius: number, turn: number) => {
        const angle = (turn * 2 - .5) * Math.PI;
        return `${(center + radius * Math.cos(angle)).toFixed(3)} ${(center + radius * Math.sin(angle)).toFixed(3)}`;
    };
    // 将圆弧分成两段，单一业务占满整圈时也能绘制。
    const mid = (start + end) / 2;
    return `M ${point(outer, start)} A ${outer} ${outer} 0 0 1 ${point(outer, mid)} A ${outer} ${outer} 0 0 1 ${point(outer, end)}` +
        ` L ${point(inner, end)} A ${inner} ${inner} 0 0 0 ${point(inner, mid)} A ${inner} ${inner} 0 0 0 ${point(inner, start)} Z`;
}

function makeArcs(products: BusinessProduct[], main: number, sectors: SectorLabel[], translate: ReturnType<typeof useLocalization>["translate"]) {
    const workers = products.reduce((sum, item) => sum + item.workers, 0);
    const byLocations = workers === 0;
    const weight = (item: BusinessProduct) => byLocations ? item.locations : item.workers;
    const total = products.reduce((sum, item) => sum + weight(item), 0);
    const inner: Arc[] = [];
    const outer: Arc[] = [];
    let cursor = 0;

    const sectorOrder = [main, ...sectors.map((_, index) => index).filter(index => index !== main)];
    for (const sector of sectorOrder) {
        const rows = products.filter(item => item.sector === sector && item.locations > 0)
            .sort((first, second) => weight(second) - weight(first) || first.product.localeCompare(second.product));
        if (rows.length === 0) continue;

        const { name, color } = sectors[sector];
        const start = cursor;
        let sectorWorkers = 0;
        let sectorLocations = 0;
        for (const [index, item] of rows.entries()) {
            const from = cursor;
            cursor += weight(item) / total;
            const label = item.product ? translate(`Resources.TITLE[${item.product}]`, item.product) : "未分类";
            outer.push({ key: `${sector}/${item.product}`, label: `${name} · ${label}`, workers: item.workers,
                locations: item.locations, start: from, end: cursor, color, opacity: shades[index % shades.length] });
            sectorWorkers += item.workers;
            sectorLocations += item.locations;
        }
        inner.push({ key: String(sector), label: name, workers: sectorWorkers, locations: sectorLocations,
            start, end: cursor, color, opacity: 1 });
    }
    return { inner, outer, byLocations, total };
}

const allocation = (arc: Arc) => Number(((arc.end - arc.start) * 100).toFixed(1)) + "%";

export const BusinessChart = memo(function BusinessChart({ listingId, main, sectors }: { listingId: string; main: number; sectors: SectorLabel[] }) {
    const detail = useJsonValue(businessDetail);
    const { translate } = useLocalization();
    const [hovered, setHovered] = useState<string | null>(null);
    const [focused, setFocused] = useState<string | null>(null);

    useEffect(() => {
        trigger("cityStockMarket", "selectBusiness", listingId);
        return () => trigger("cityStockMarket", "selectBusiness", "");
    }, [listingId]);

    const arcs = useMemo(() => detail.id === listingId ? makeArcs(detail.products, main, sectors, translate) : null,
        [detail, listingId, main, sectors, translate]);
    if (!arcs?.total) return <div className="csm-business-chart csm-business-empty">{arcs ? "暂无本地业务样本。" : "读取业务构成…"}</div>;

    const { inner, outer, byLocations, total } = arcs;
    const activeKey = hovered ?? focused;
    const active = outer.find(item => item.key === activeKey) ?? inner.find(item => item.key === activeKey);
    const draw = (items: Arc[], inside: number, outside: number) => items.filter(item => item.end > item.start).map(item =>
        <path key={item.key} d={ringPath(inside, outside, item.start, item.end)} fill={item.color}
            fillOpacity={item.key === activeKey ? 1 : item.opacity} className="csm-business-slice"
            data-active={item.key === activeKey} onMouseEnter={() => setHovered(item.key)} />
    );

    return (
        <section className="csm-business-chart" aria-label="细分业务构成">
            <div className="csm-business-panel">
                <div className="csm-business-rings">
                    <svg viewBox={`0 0 ${viewport} ${viewport}`} aria-hidden="true" onMouseLeave={() => setHovered(null)}>
                        {draw(inner, 32, 49)}{draw(outer, 52, 76)}
                    </svg>
                    <div className="csm-business-ring-center"><small>{byLocations ? "营业点" : "在岗人数"}</small><strong>{total}</strong></div>
                </div>
                <div className="csm-business-legend" aria-label="细分业务图例" onMouseLeave={() => setHovered(null)}>
                    {outer.map(item => <button key={item.key} type="button" className="csm-business-legend-item"
                        title={item.label} aria-label={`${item.label}，在岗 ${item.workers}，营业点 ${item.locations}，占比 ${allocation(item)}`}
                        data-active={item.key === activeKey} onMouseEnter={() => setHovered(item.key)} onFocus={() => setFocused(item.key)}
                        onBlur={() => setFocused(null)} onClick={() => setFocused(item.key)}>
                        <i className="csm-dot" style={{ backgroundColor: item.color, opacity: item.opacity }} />
                        <span>{item.label}</span><strong>{allocation(item)}</strong>
                    </button>)}
                </div>
            </div>
            <div className="csm-business-inspect" role="status">
                {active ? `${active.label} · 在岗 ${active.workers} · 营业点 ${active.locations} · 占比 ${allocation(active)}`
                    : `内环 大类 · 外环 细分 · 按${byLocations ? "营业点" : "在岗人数"}计算`}
            </div>
        </section>
    );
});
