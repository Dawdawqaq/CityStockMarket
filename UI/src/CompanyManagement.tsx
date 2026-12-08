import React, { ReactNode, useEffect, useState } from "react";
import { bindValue, trigger, useValue } from "cs2/api";
import { bindJsonValue, useJsonValue } from "./jsonBinding";
import { ShareIssuePanel, type FinanceState } from "./ChaosPanel";
import { ReliefPanel } from "./ReliefPanel";
import { useMarketText } from "./i18n";
import { compareSortValues, SortHeader, SortDirection } from "./SortHeader";

interface ManagedListing {
    id: string;
    name: string;
    ticker: number;
    sector: number;
    price: number;
    locations: number;
    workers: number;
    shares: number;
    active: boolean;
    operatingMargin?: number;
    exemptFromSlots?: boolean;
}

interface SuspendedBrand { id: string; name: string }
const group = "cityStockMarket";
const suspendedBinding = bindJsonValue<SuspendedBrand[]>(group, "suspendedBrands", []);
const statusBinding = bindValue(group, "managementStatus", "");
let sequence = 0;

interface Props {
    initialListingId: string;
    initialView?: "listed" | "ipo" | "suspended";
    listings: ManagedListing[];
    sectors: { name: string; color: string }[];
    automatic: boolean;
    ipo: ReactNode;
    finance?: FinanceState;
    formatCount: (value: number) => string;
    formatCash: (value: number) => string;
    formatPrice: (cents: number) => string;
    openHolding: (id: string, risk?: boolean) => void;
    openMarket: (id: string) => void;
}

function margin(company: ManagedListing) {
    return company.operatingMargin == null ? null : company.operatingMargin * 100;
}

function isManagedListing(row: SuspendedBrand | ManagedListing): row is ManagedListing {
    return "ticker" in row;
}

export function CompanyManagement({ initialListingId, initialView, listings, sectors, automatic, ipo, finance, formatCount, formatCash, formatPrice, openHolding, openMarket }: Props) {
    const t = useMarketText();
    const suspended = useJsonValue(suspendedBinding);
    const receipt = useValue(statusBinding);
    const [view, setView] = useState<"listed" | "ipo" | "suspended">(() => initialView ?? (listings.length === 0 && !automatic ? "ipo" : "listed"));
    const [id, select] = useState(initialListingId);
    const [query, setQuery] = useState("");
    const [sort, setSort] = useState<{ field: "workers" | "locations" | "margin"; direction: SortDirection }>({ field: "workers", direction: "descending" });
    const [confirm, setConfirm] = useState<ManagedListing | null>(null);
    const [pending, setPending] = useState(0);
    const [feedback, setFeedback] = useState("");
    const matches = (row: SuspendedBrand) => row.name.toLowerCase().includes(query.trim().toLowerCase());
    const sorted = listings.filter(row => matches(row) || String(row.ticker).includes(query.trim())).sort((a, b) => {
        const value = (company: ManagedListing) => sort.field === "margin" ? margin(company) : company[sort.field];
        return compareSortValues(value(a), value(b), sort.direction) || a.name.localeCompare(b.name);
    });
    const rows: (ManagedListing | SuspendedBrand)[] = view === "listed"
        ? sorted : suspended.filter(matches).sort((a, b) => a.name.localeCompare(b.name));
    const selected = rows.find(row => row.id === id) ?? rows[0];
    const company = selected && isManagedListing(selected) ? selected : undefined;
    const columns = [
        { field: "workers", label: t("在岗", "Staff") },
        { field: "locations", label: t("营业点", "Sites") },
        { field: "margin", label: t("利润率", "Margin") }
    ] as const;

    useEffect(() => {
        if (!pending) return;
        const prefix = `${pending}|`;
        if ((receipt ?? "").startsWith(prefix)) {
            setFeedback(receipt.slice(prefix.length));
            setPending(0);
            return;
        }
        const timeout = window.setTimeout(() => {
            setFeedback(t("未收到回执，请先核对挂牌名单。", "No receipt received. Check the listing before trying again."));
            setPending(0);
        }, 6000);
        return () => window.clearTimeout(timeout);
    }, [pending, receipt, t]);

    function submit(brand: SuspendedBrand, restore: boolean, ticker: number) {
        if (pending) return;
        const request = ++sequence;
        setPending(request);
        setConfirm(null);
        setFeedback("");
        trigger(group, "manageListing", brand.id, ticker, restore, request);
    }

    const currentMargin = company ? margin(company) : null;
    const riskPosition = company && finance?.ready && finance.finite
        ? finance.positions.find(position => position.ticker === company.ticker)
        : undefined;
    const hasAnyPosition = company ? company.shares > 0 || Boolean(riskPosition) : false;
    return <section className="csm-management">
        <nav className="csm-management-nav" aria-label={t("企业管理", "Company management")}>
            <div className="csm-segmented">
                <button className="csm-button csm-segment" type="button" aria-pressed={view === "listed"} onClick={() => { setConfirm(null); setQuery(""); setView("listed"); }}>{t("已上市 {0}", "Listed {0}", listings.length)}</button>
                <button className="csm-button csm-segment" type="button" aria-pressed={view === "ipo"} onClick={() => { setConfirm(null); setView("ipo"); }}>{t("待上市", "IPO candidates")}</button>
                <button className="csm-button csm-segment" type="button" aria-pressed={view === "suspended"} onClick={() => { setConfirm(null); setQuery(""); setView("suspended"); }}>{t("已退市 {0}", "Delisted {0}", suspended.length)}</button>
            </div>
        </nav>
        {feedback && <div className="csm-management-receipt csm-surface csm-feedback-ok" role="status">{feedback}</div>}
        {view === "ipo" ? ipo : <div className="csm-body csm-ipo">
            <aside className="csm-list">
                <div className="csm-management-search">
                    <input className="csm-input" type="text" aria-label={t("搜索企业", "Search companies")}
                        placeholder={view === "listed" ? t("搜索企业或股票代码…", "Search name or ticker…") : t("搜索已退市企业…", "Search delisted companies…")}
                        value={query} onChange={event => { setQuery(event.target.value); setConfirm(null); }} />
                </div>
                <div className="csm-row csm-labels csm-management-list-row csm-table-head">
                    <span className="csm-brand">{t("企业", "Company")}</span>
                    {view === "listed" ? columns.map(({ field, label }) => <SortHeader key={field} className="csm-management-number csm-number" label={label}
                        direction={sort.field === field ? sort.direction : undefined}
                        onClick={() => setSort(current => ({ field, direction: current.field === field && current.direction === "descending" ? "ascending" : "descending" }))} />)
                        : <small className="csm-badge" data-tone="warning">{t("暂停上市资格", "Listing suspended")}</small>}
                </div>
                <div className="csm-list-scroll">
                    {rows.map(row =>
                        <button key={row.id} type="button" className="csm-row csm-stock csm-management-list-row csm-table-row" aria-pressed={selected?.id === row.id}
                            onClick={() => { select(row.id); setConfirm(null); }}>
                            <span className="csm-brand">
                                {isManagedListing(row) && <i className="csm-dot" style={{ backgroundColor: sectors[row.sector]?.color }} />}
                                <span className="csm-brand-title" title={row.name}>{row.name}</span>
                            </span>
                            {isManagedListing(row) && <>
                                <span className="csm-management-number csm-number">{formatCount(row.workers)}</span>
                                <span className="csm-management-number csm-number">{formatCount(row.locations)}</span>
                                <span className="csm-management-number csm-number">{margin(row) == null ? "—" : `${margin(row)?.toFixed(1)}%`}</span>
                            </>}
                        </button>)}
                    {!selected && <p className="csm-empty">{query.trim() ? t("没有匹配的企业。", "No matching companies.") : view === "listed" ? t("暂无上市企业。", "No listed companies.") : t("暂无主动退市企业。", "No voluntarily delisted companies.")}</p>}
                </div>
            </aside>
            <section className="csm-treasury csm-ipo-detail csm-management-detail">
                {selected && <div className="csm-ipo-heading">
                    <h2 title={selected.name}>{selected.name}</h2>
                    {company && <div className="csm-company-actions">
                        <button className="csm-button csm-ghost" type="button" onClick={() => openMarket(company.id)}>{t("查看行情", "View quote")}</button>
                    </div>}
                </div>}
                {company && <>
                    <div className="csm-treasury-balances csm-stat-group">
                        <div className="csm-treasury-metric"><span>{t("板块与席位", "Sector and seat")}</span><strong>{sectors[company.sector]?.name}</strong>
                            <small>{company.exemptFromSlots ? t("不占活跃席位", "No active seat occupied") : t("占用 1 个席位", "Occupies one seat")}</small></div>
                        <div className="csm-treasury-metric"><span>{t("营业点 / 在岗", "Locations / staff")}</span>
                            <strong>{`${formatCount(company.locations)} / ${formatCount(company.workers)}`}</strong></div>
                        <div className="csm-treasury-metric"><span>{t("利润率", "Profit margin")}</span>
                            <strong>{currentMargin == null ? "—" : `${currentMargin.toFixed(1)}%`}</strong></div>
                        <div className="csm-treasury-metric"><span>{t("我的持仓", "My position")}</span><strong>{t("{0} 股", "{0} shares", formatCount(company.shares))}</strong>
                            {riskPosition && <small>{riskPosition.isShort ? t("做空 {0} 股", "Short {0} shares", formatCount(riskPosition.shares)) : t("2×融资 {0} 股", "2× Margin {0} shares", formatCount(riskPosition.shares))}</small>}</div>
                    </div>
                    <ReliefPanel key={company.id} listingId={company.id} format={formatCash} />
                    <ShareIssuePanel key={`issue-${company.id}`} listing={company} state={finance} formatMoney={formatPrice} />
                    <div className="csm-management-action csm-surface">
                        <strong>{t("主动退市", "Voluntary delisting")}</strong>
                        {hasAnyPosition ? <>
                            <p>{t("请先处理全部现货、融资或做空持仓。停牌股票须等待恢复交易或满足清算条件。", "Close all spot, margin, or short positions first. Halted shares must wait for trading to resume or liquidation eligibility.")}</p>
                            <button className="csm-button csm-ghost csm-ghost-outlined" type="button" onClick={() => openHolding(company.id, Boolean(riskPosition) && company.shares === 0)}>{company.active ? t("前往持仓处理", "Manage position") : t("查看停牌持仓", "Review halted position")}</button>
                        </> : confirm?.id === company.id && confirm.ticker === company.ticker ? <>
                            <p data-tone="warning">{t("退市会清除个股行情历史并暂停该品牌的上市资格。企业继续在城内经营。", "Delisting clears its stock history and blocks relisting. The business continues operating in the city.")}</p>
                            <p>{automatic ? t("自动补位在下一轮采样发生，仍受容量和板块配额限制。", "Automatic admission resumes next sample, subject to seat and sector limits.")
                                : t("退市后可按当前席位和板块配额审批其他企业。", "After delisting, you can approve candidates under current seat and sector limits.")}</p>
                            <button className="csm-button csm-ghost csm-ghost-outlined" type="button" onClick={() => setConfirm(null)}>{t("取消", "Cancel")}</button>
                            <button className="csm-button csm-button--primary" type="button" data-action="liquidate" disabled={Boolean(pending)} onClick={() => submit(company, false, confirm.ticker)}>{t("确认退市", "Confirm delisting")}</button>
                        </> : <button className="csm-button csm-ghost csm-ghost-outlined" type="button" disabled={Boolean(pending)} onClick={() => setConfirm(company)}>{t("申请退市", "Review delisting")}</button>}
                    </div>
                </>}
                {view === "suspended" && selected && <div className="csm-management-action csm-surface">
                    <strong className="csm-badge" data-tone="warning">{t("上市资格已暂停", "Listing eligibility suspended")}</strong>
                    <p>{automatic ? t("恢复资格后，交易所从下一轮采样起按当前门槛和席位自动评估。", "After restoration, automatic admission will review the brand from the next sample under current rules.")
                        : t("恢复资格后，达标企业会在下一轮采样进入「待上市」，由你审批。", "After restoration, the brand reappears in IPO candidates on the next sample if eligible.")}</p>
                    <button className="csm-button csm-button--primary" type="button" disabled={Boolean(pending)} onClick={() => submit(selected, true, 0)}>{t("恢复上市资格", "Restore listing eligibility")}</button>
                </div>}
            </section>
        </div>}
    </section>;
}
