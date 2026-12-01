import { MarketText, useMarketText } from "./i18n";
import React, { useEffect, useRef, useState } from "react";
import { bindJsonValue, useJsonValue } from "./jsonBinding";
import { Tooltip } from "cs2/ui";

interface Headline { id: number; listingId: string; text: string }
interface Feed {
    sampled: boolean;
    localBrands: number;
    listed: number;
    open: number;
    headlines: Headline[];
}

const news = bindJsonValue<Feed>("cityStockMarket", "news", { sampled: false, localBrands: 0, listed: 0, open: 0, headlines: [] });
const displayMs = 9000;

function cityBrief(t: MarketText, feed: Feed, index: number): Headline {
    const listings = t("全市监测 {0} 个品牌 · 已上市 {1} 只", "Citywide · {0} brands tracked · {1} listed", feed.localBrands, feed.listed);
    const market = t("市场概况　当前 {0} 只上市股正常交易", "Market brief · {0} listed stocks trading", feed.open);
    return { id: 0, listingId: "", text: !feed.sampled ? t("正在汇总本市首批行情……", "Preparing the city’s first market quotes…") : index % 2 === 0 ? listings : market };
}

export function NewsTicker({ openListing, cityName }: { openListing: (id: string) => void; cityName: string }) {
    const t = useMarketText();
    const feed = useJsonValue(news);
    const latestFeed = useRef(feed);
    latestFeed.current = feed;
    const [current, setCurrent] = useState(() => ({ item: feed.headlines[0] ?? cityBrief(t, feed, 0), sequence: 0 }));
    const seen = useRef(current.item.id ? [current.item.id] : []);
    const [hovered, setHovered] = useState(false);
    const [focused, setFocused] = useState(false);

    useEffect(() => {
        if (hovered || focused) return;
        // 采样更新只更新候选队列，正在阅读的标题保持到轮播结束。
        const timer = window.setTimeout(() => {
            const next = latestFeed.current.headlines.find(item => !seen.current.includes(item.id));
            if (next) {
                seen.current.push(next.id);
                if (seen.current.length > 20) seen.current.shift();
            }
            setCurrent({ item: next ?? cityBrief(t, latestFeed.current, current.sequence + 1), sequence: current.sequence + 1 });
        }, displayMs);
        return () => window.clearTimeout(timer);
    }, [current.sequence, hovered, focused]);

    const { item, sequence } = current;
    return (
        <section className="csm-news-ticker" aria-label={t("滚动财报新闻", "Market news ticker")} onMouseEnter={() => setHovered(true)} onMouseLeave={() => setHovered(false)}>
            <strong className="csm-news-label" title={cityName ? t("{0} 财经", "{0} Finance", cityName) : t("城市财经", "City Finance")}>{cityName ? t("{0} 财经", "{0} Finance", cityName) : t("城市财经", "City Finance")}</strong>
            <div className="csm-news-frame">
                {item.listingId ? <Tooltip tooltip={item.text} key={sequence}>
                    <button type="button" className="csm-news-message csm-button" aria-label={t("查看个股。{0}", "View stock. {0}", item.text)}
                        onClick={() => openListing(item.listingId)} onFocus={() => setFocused(true)} onBlur={() => setFocused(false)}>
                        {item.text}
                    </button>
                </Tooltip> : <span key={sequence} className="csm-news-message">{item.text}</span>}
            </div>
        </section>
    );
}
