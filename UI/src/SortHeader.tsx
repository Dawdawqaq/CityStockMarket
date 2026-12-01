import React from "react";
import { useMarketText } from "./i18n";

export type SortDirection = "ascending" | "descending";

export function SortHeader({ label, direction, onClick, className, resets = false }: {
    label: string;
    direction?: SortDirection;
    onClick: () => void;
    className: string;
    resets?: boolean;
}) {
    const t = useMarketText();
    const hint = direction === "descending" ? t("当前降序，点击切换升序", "Descending. Click to sort ascending.")
        : direction === "ascending" && resets ? t("当前升序，点击恢复默认顺序", "Ascending. Click to restore the default order.")
        : direction === "ascending" ? t("当前升序，点击切换降序", "Ascending. Click to sort descending.")
        : t("点击按此列降序", "Click to sort descending.");
    return <button type="button" className={`${className} csm-sort csm-table-sort`} data-direction={direction}
        aria-label={`${label}，${hint}`} title={hint} onClick={onClick}>
        {label}
        <span className="csm-sort-arrows" aria-hidden="true"><i className="csm-sort-asc" /><i className="csm-sort-desc" /></span>
    </button>;
}

export function compareSortValues(first: number | null, second: number | null, direction: SortDirection) {
    if (first === null) return second === null ? 0 : 1;
    if (second === null) return -1;
    return direction === "ascending" ? first - second : second - first;
}
