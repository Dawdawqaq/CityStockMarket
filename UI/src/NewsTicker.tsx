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

function cityBrief(feed: Feed, index: number): Headline {
    const listings = `全市监测 ${feed.localBrands} 个品牌 · 已上市 ${feed.listed} 只`;
    const market = `市场概况　当前 ${feed.open} 只上市股正常交易`;
    return { id: 0, listingId: "", text: !feed.sampled ? "正在汇总本市首批行情……" : index % 2 === 0 ? listings : market };
}

export function NewsTicker({ openListing, cityName }: { openListing: (id: string) => void; cityName: string }) {
    const feed = useJsonValue(news);
    const latestFeed = useRef(feed);
    latestFeed.current = feed;
    const [current, setCurrent] = useState(() => ({ item: feed.headlines[0] ?? cityBrief(feed, 0), sequence: 0 }));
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
            setCurrent({ item: next ?? cityBrief(latestFeed.current, current.sequence + 1), sequence: current.sequence + 1 });
        }, displayMs);
        return () => window.clearTimeout(timer);
    }, [current.sequence, hovered, focused]);

    const { item, sequence } = current;
    return (
        <section className="csm-news-ticker" aria-label="滚动财报新闻" onMouseEnter={() => setHovered(true)} onMouseLeave={() => setHovered(false)}>
            <strong className="csm-news-label" title={cityName ? `${cityName} 财经` : "城市财经"}>{cityName ? `${cityName} 财经` : "城市财经"}</strong>
            <div className="csm-news-frame">
                {item.listingId ? <Tooltip tooltip={item.text} key={sequence}>
                    <button type="button" className="csm-news-message" aria-label={`查看个股。${item.text}`}
                        onClick={() => openListing(item.listingId)} onFocus={() => setFocused(true)} onBlur={() => setFocused(false)}>
                        {item.text}
                    </button>
                </Tooltip> : <span key={sequence} className="csm-news-message">{item.text}</span>}
            </div>
        </section>
    );
}
