import { createContext, useContext } from "react";

export type MarketText = (chinese: string, english: string, ...values: (number | string)[]) => string;

function format(pattern: string, values: (number | string)[]) {
    return pattern.replace(/\{(\d+)\}/g, (placeholder, index: string) => String(values[Number(index)] ?? placeholder));
}

const chineseText: MarketText = (chinese, _english, ...values) => format(chinese, values);
const englishText: MarketText = (_chinese, english, ...values) => format(english, values);

export const marketText = (locale?: string): MarketText => locale === "en" ? englishText : chineseText;
export const MarketLanguage = createContext<MarketText>(chineseText);
export const useMarketText = () => useContext(MarketLanguage);
