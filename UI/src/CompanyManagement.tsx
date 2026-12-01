import React, { ReactNode, useEffect, useState } from "react";
import { bindValue, trigger, useValue } from "cs2/api";
import { bindJsonValue, useJsonValue } from "./jsonBinding";
import { ReliefPanel } from "./ReliefPanel";
import { useMarketText } from "./i18n";

interface ManagedListing {
    id: string;
    name: string;
    ticker: number;
    sector: number;
    locations: number;
    workers: number;
    shares: number;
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
    listings: ManagedListing[];
    sectors: { name: string; color: string }[];
    automatic: boolean;
    ipo: ReactNode;
    formatCount: (value: number) => string;
    formatCash: (value: number) => string;
    openHolding: (id: string) => void;
}

function margin(company: ManagedListing) {
    return company.operatingMargin == null ? null : company.operatingMargin * 100;
}

function isManagedListing(row: SuspendedBrand | ManagedListing): row is ManagedListing {
    return "ticker" in row;
}

export function CompanyManagement({ initialListingId, listings, sectors, automatic, ipo, formatCount, formatCash, openHolding }: Props) {
    const t = useMarketText();
    const suspended = useJsonValue(suspendedBinding);
    const receipt = useValue(statusBinding);
    const [view, setView] = useState<"listed" | "ipo" | "suspended">("listed");
    const [id, select] = useState(initialListingId);
    const [sort, setSort] = useState<"workers" | "locations" | "margin">("workers");
    const [confirm, setConfirm] = useState<ManagedListing | null>(null);
    const [pending, setPending] = useState(0);
    const [feedback, setFeedback] = useState("");
    const selected = (view === "listed" ? listings : suspended).find(row => row.id === id) ?? (view === "listed" ? listings[0] : suspended[0]);
    const company = view === "listed" ? listings.find(row => row.id === selected?.id) : undefined;
    const sorted = [...listings].sort((a, b) => sort === "margin"
        ? (margin(a) ?? Infinity) - (margin(b) ?? Infinity) || a.name.localeCompare(b.name)
        : b[sort] - a[sort] || a.name.localeCompare(b.name));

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
    return <section className="csm-management">
        <nav className="csm-management-nav" aria-label={t("企业管理", "Company management")}>
            <button type="button" aria-pressed={view === "listed"} onClick={() => { setConfirm(null); setView("listed"); }}>{t("已上市", "Listed")}</button>
            <button type="button" aria-pressed={view === "ipo"} onClick={() => { setConfirm(null); setView("ipo"); }}>{t("待上市", "IPO candidates")}</button>
            <button type="button" aria-pressed={view === "suspended"} onClick={() => { setConfirm(null); setView("suspended"); }}>{t("已退市", "Delisted")}</button>
        </nav>
        {feedback && <div className="csm-management-receipt" role="status">{feedback}</div>}
        {view === "ipo" ? ipo : <div className="csm-body csm-ipo">
            <aside className="csm-list">
                {view === "listed" && <div className="csm-management-sort">
                    <button type="button" aria-pressed={sort === "workers"} onClick={() => setSort("workers")}>{t("在岗 ↓", "Staff ↓")}</button>
                    <button type="button" aria-pressed={sort === "locations"} onClick={() => setSort("locations")}>{t("营业点 ↓", "Locations ↓")}</button>
                    <button type="button" aria-pressed={sort === "margin"} onClick={() => setSort("margin")}>{t("利润率 ↑", "Margin ↑")}</button>
                </div>}
                <div className="csm-list-scroll">
                    {(view === "listed" ? sorted : [...suspended].sort((a, b) => a.name.localeCompare(b.name))).map(row =>
                        <button key={row.id} type="button" className="csm-row csm-stock csm-ipo-row" aria-pressed={selected?.id === row.id}
                            onClick={() => { select(row.id); setConfirm(null); }}>
                            <span className="csm-brand">
                                {isManagedListing(row) && <i className="csm-dot" style={{ backgroundColor: sectors[row.sector]?.color }} />}
                                <span className="csm-brand-title" title={row.name}>{row.name}</span>
                            </span>
                            {isManagedListing(row) && <small>{sort === "workers" ? formatCount(row.workers) : sort === "locations" ? formatCount(row.locations)
                                : margin(row) == null ? "—" : `${margin(row)?.toFixed(1)}%`}</small>}
                        </button>)}
                    {!selected && <p className="csm-empty">{view === "listed" ? t("暂无上市企业。", "No listed companies.") : t("暂无主动退市企业。", "No voluntarily delisted companies.")}</p>}
                </div>
            </aside>
            <section className="csm-treasury csm-ipo-detail csm-management-detail">
                {selected && <h2>{selected.name}</h2>}
                {company && <>
                    <div className="csm-treasury-balances">
                        <div className="csm-treasury-metric"><span>{t("板块与席位", "Sector and seat")}</span><strong>{sectors[company.sector]?.name}</strong>
                            <small>{company.exemptFromSlots ? t("不占活跃席位", "No active seat occupied") : t("占用 1 个席位", "Occupies one seat")}</small></div>
                        <div className="csm-treasury-metric"><span>{t("营业点 / 在岗", "Locations / staff")}</span>
                            <strong>{`${formatCount(company.locations)} / ${formatCount(company.workers)}`}</strong></div>
                        <div className="csm-treasury-metric"><span>{t("利润率", "Profit margin")}</span>
                            <strong>{currentMargin == null ? "—" : `${currentMargin.toFixed(1)}%`}</strong></div>
                        <div className="csm-treasury-metric"><span>{t("我的持仓", "My position")}</span><strong>{t("{0} 股", "{0} shares", formatCount(company.shares))}</strong></div>
                    </div>
                    <ReliefPanel key={company.id} listingId={company.id} format={formatCash} />
                    <div className="csm-management-action">
                        <strong>{t("主动退市", "Voluntary delisting")}</strong>
                        {company.shares > 0 ? <>
                            <p>{t("请先处理全部持仓。停牌股票须等待恢复交易或满足清算条件。", "Close the position first. For halted shares, wait for trading to resume or for liquidation eligibility.")}</p>
                            <button type="button" onClick={() => openHolding(company.id)}>{t("前往持仓", "Open portfolio")}</button>
                        </> : confirm?.id === company.id && confirm.ticker === company.ticker ? <>
                            <p>{t("退市会清除个股行情历史并暂停该品牌的上市资格。企业继续在城内经营。", "Delisting clears its stock history and blocks relisting. The business continues operating in the city.")}</p>
                            <p>{automatic ? t("自动补位在下一轮采样发生，仍受容量和板块配额限制。", "Automatic admission resumes next sample, subject to seat and sector limits.")
                                : t("退市后可按当前席位和板块配额审批其他企业。", "After delisting, you can approve candidates under current seat and sector limits.")}</p>
                            <button type="button" onClick={() => setConfirm(null)}>{t("取消", "Cancel")}</button>
                            <button type="button" data-action="liquidate" disabled={Boolean(pending)} onClick={() => submit(company, false, confirm.ticker)}>{t("确认退市", "Confirm delisting")}</button>
                        </> : <button type="button" disabled={Boolean(pending)} onClick={() => setConfirm(company)}>{t("申请退市", "Review delisting")}</button>}
                    </div>
                </>}
                {view === "suspended" && selected && <div className="csm-management-action">
                    <p>{t("该品牌继续在城内经营。恢复资格后，将按现行 IPO 门槛和配额重新审核。", "The brand can still operate locally. Restoring eligibility puts it back under current IPO rules and quotas.")}</p>
                    <button type="button" disabled={Boolean(pending)} onClick={() => submit(selected, true, 0)}>{t("恢复上市资格", "Restore listing eligibility")}</button>
                </div>}
            </section>
        </div>}
    </section>;
}
