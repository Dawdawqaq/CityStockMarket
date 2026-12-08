import { MarketText, useMarketText } from "./i18n";
import React, { useEffect, useRef, useState } from "react";
import { bindJsonValue, useJsonValue } from "./jsonBinding";
import { Tooltip } from "cs2/ui";

interface Headline { id: number; kind?: number; age?: number; listingId: string; sender?: string; text: string }
interface Feed {
    sampled: boolean;
    localBrands: number;
    listed: number;
    open: number;
    headlines: Headline[];
}

const news = bindJsonValue<Feed>("cityStockMarket", "news", { sampled: false, localBrands: 0, listed: 0, open: 0, headlines: [] });
const normalDisplayMs = 6000;
const burstDisplayMs = 3500;
const freshMaxAge = 2;

function cityBrief(t: MarketText, feed: Feed, index: number): Headline {
    const listings = t("盘面播报　全市 {0} 家品牌纳入跟踪，{1} 只个股挂牌交易", "Wire · Tracking {0} local brands · {1} listed on the board", feed.localBrands, feed.listed);
    const market = t("交易大厅　当前 {0} 只上市股正常撮合，市场交投平稳", "Trading floor · {0} listed stocks actively trading", feed.open);
    return { id: 0, kind: 0, listingId: "", text: !feed.sampled ? t("盘前集合竞价中，正在汇总首批企业经营数据……", "Pre-market auction · Preparing the city’s opening market quotes…") : index % 2 === 0 ? listings : market };
}

function pickNextHeadline(headlines: Headline[], seenIds: number[], freshOnly: boolean): Headline | undefined {
    let best: Headline | undefined;
    for (let i = headlines.length - 1; i >= 0; i--) {
        const item = headlines[i];
        if (!item || seenIds.includes(item.id)) continue;
        if (freshOnly && (item.age ?? 0) > freshMaxAge && item.kind !== 2) continue;
        if (!best) {
            best = item;
            continue;
        }
        const itemAlert = item.kind === 2;
        const bestAlert = best.kind === 2;
        if ((itemAlert && !bestAlert) || (itemAlert === bestAlert && item.id > best.id))
            best = item;
    }
    return best;
}

function formatHeadlineMeta(t: MarketText, item: Headline, cityName: string) {
    const kind = item.kind ?? 0;
    const labelText = kind === 1
        ? t("市民热议", "Citizen buzz")
        : kind === 2
            ? t("市场警报", "Market alert")
            : cityName ? t("{0} 财经", "{0} Finance", cityName) : t("城市财经", "City Finance");
    const labelClass = kind === 1
        ? "csm-news-label csm-news-label--resident"
        : kind === 2
            ? "csm-news-label csm-news-label--alert"
            : "csm-news-label";
    const displayText = kind === 1 && item.sender
        ? t("{0}：{1}", "{0}: {1}", item.sender, item.text)
        : item.text;
    return { labelText, labelClass, displayText };
}

export function NewsTicker({ openListing, cityName }: { openListing: (id: string) => void; cityName: string }) {
    const t = useMarketText();
    const feed = useJsonValue(news);
    const latestFeed = useRef(feed);
    latestFeed.current = feed;
    const initial = pickNextHeadline(feed.headlines, [], true) ?? cityBrief(t, feed, 0);
    const [current, setCurrent] = useState(() => ({ item: initial, sequence: 0 }));
    const seen = useRef<number[]>(initial.id ? [initial.id] : []);
    const [hovered, setHovered] = useState(false);
    const [focused, setFocused] = useState(false);
    const [expanded, setExpanded] = useState(false);

    function markSeen(id: number) {
        if (!id || seen.current.includes(id)) return;
        seen.current.push(id);
        if (seen.current.length > 40) seen.current.shift();
    }

    // 实时插队：未暂停浏览时，新来的市场警报或结束占位概况立即切到最新消息。
    useEffect(() => {
        if (hovered || focused || expanded) return;
        const alert = pickNextHeadline(feed.headlines.filter(h => h.kind === 2), seen.current, true);
        if (alert && alert.id !== current.item.id) {
            markSeen(alert.id);
            setCurrent(prev => ({ item: alert, sequence: prev.sequence + 1 }));
            return;
        }
        if (current.item.id === 0) {
            const fresh = pickNextHeadline(feed.headlines, seen.current, true);
            if (fresh) {
                markSeen(fresh.id);
                setCurrent(prev => ({ item: fresh, sequence: prev.sequence + 1 }));
            }
        }
    }, [feed.headlines, hovered, focused, expanded]);

    useEffect(() => {
        if (hovered || focused || expanded) return;
        const unseenFreshCount = latestFeed.current.headlines.filter(
            item => !seen.current.includes(item.id) && ((item.age ?? 0) <= freshMaxAge || item.kind === 2)
        ).length;
        const waitMs = unseenFreshCount >= 3 ? burstDisplayMs : normalDisplayMs;
        const timer = window.setTimeout(() => {
            const next = pickNextHeadline(latestFeed.current.headlines, seen.current, true);
            if (next) markSeen(next.id);
            setCurrent(prev => ({ item: next ?? cityBrief(t, latestFeed.current, prev.sequence + 1), sequence: prev.sequence + 1 }));
        }, waitMs);
        return () => window.clearTimeout(timer);
    }, [current.sequence, hovered, focused, expanded]);

    const { item, sequence } = current;
    const { labelText, labelClass, displayText } = formatHeadlineMeta(t, item, cityName);
    const hasUnreadAlert = !expanded && feed.headlines.some(h => h.kind === 2 && !seen.current.includes(h.id));
    const drawerItems = expanded ? [...feed.headlines].reverse() : [];

    return (
        <section className="csm-news-ticker" aria-label={t("滚动财报新闻", "Market news ticker")} onMouseEnter={() => setHovered(true)} onMouseLeave={() => setHovered(false)}>
            <div className="csm-news-bar">
                <strong className={labelClass} title={labelText}>{labelText}</strong>
                <div className="csm-news-frame">
                    {item.listingId ? <Tooltip tooltip={displayText} key={sequence}>
                        <button type="button" className="csm-news-message csm-button" aria-label={t("查看个股。{0}", "View stock. {0}", displayText)}
                            onClick={() => openListing(item.listingId)} onFocus={() => setFocused(true)} onBlur={() => setFocused(false)}>
                            {displayText}
                        </button>
                    </Tooltip> : <span key={sequence} className="csm-news-message">{displayText}</span>}
                </div>
                <button type="button" className="csm-button csm-ghost csm-news-toggle" aria-expanded={expanded}
                    data-alert={hasUnreadAlert ? "true" : undefined}
                    onClick={() => setExpanded(value => !value)}>
                    {expanded ? t("收起", "Hide") : feed.headlines.length > 0 ? t("动态 ({0})", "Feed ({0})", feed.headlines.length) : t("动态", "Feed")}
                </button>
            </div>
            {expanded && <div className="csm-news-drawer" role="region" aria-label={t("近期财经动态", "Recent market feed")}>
                {drawerItems.length === 0 ? <small className="csm-news-drawer-empty">{t("暂无更多动态，等待下一轮采样。", "No recent headlines yet. Waiting for next sample.")}</small>
                    : drawerItems.map(entry => {
                        const meta = formatHeadlineMeta(t, entry, cityName);
                        const age = entry.age ?? 0;
                        const ageLabel = age === 0 ? t("刚刚", "Now") : t("{0}轮前", "{0}s ago", age);
                        return <div key={entry.id} className="csm-news-drawer-row">
                            <strong className={meta.labelClass}>{meta.labelText}</strong>
                            <div className="csm-news-drawer-text">
                                {entry.listingId ? <button type="button" className="csm-button csm-news-message"
                                    onClick={() => { openListing(entry.listingId); setExpanded(false); }} title={meta.displayText}>
                                    {meta.displayText}
                                </button> : <span className="csm-news-message" title={meta.displayText}>{meta.displayText}</span>}
                            </div>
                            <small className="csm-news-age">{ageLabel}</small>
                        </div>;
                    })}
            </div>}
        </section>
    );
}
