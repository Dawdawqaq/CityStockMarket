import { bindValue, trigger, useValue } from "cs2/api";
import { Tooltip } from "cs2/ui";
import React, { useEffect, useState } from "react";
import { useMarketText } from "./i18n";
import { bindJsonValue, useJsonValue } from "./jsonBinding";

export interface RiskListing {
    id: string;
    ticker: number;
    name: string;
    active: boolean;
    price: number;
}

export interface RiskPosition {
    ticker: number;
    shares: number;
    isShort: boolean;
    entry: number;
    debt: number;
    escrow: number;
    openingDebit?: number;
    equity: number;
    pnl: number;
    canClose: boolean;
}

export interface FinanceState {
    ready: boolean;
    finite: boolean;
    available: number;
    pendingCredit: number;
    loans: number;
    positions: RiskPosition[];
    shareLimit: number;
    issueCap: number;
    financeFeeBps?: number;
    creditTier?: number;
    debtRatio?: number;
    stage?: number;
    issuedTickers?: number[];
}

export interface RegulatoryState {
    enabled?: boolean;
    scrutiny: number;
    inquiryActive: boolean;
    pendingFine: number;
    defyFine: number;
    sector?: number;
}

export enum FinanceAction { Margin = 1, Short = 2, Close = 3, Issue = 4, SettleInquiry = 7, DefyInquiry = 8, StabilizeMarket = 9 }
type OrderAction = FinanceAction.Margin | FinanceAction.Short | FinanceAction.Issue;

const group = "cityStockMarket";
const issueBinding = bindJsonValue<{ id: string; shares: number; quote: number; error: string; target: string } | null>(group, "chaosIssue", null);
const receiptBinding = bindValue(group, "chaosReceipt", "");
let lastRequest = 0;

export function nextFinanceRequest() {
    lastRequest = Math.max(Date.now(), lastRequest + 1);
    return lastRequest;
}

function sendChaosOrder(kind: FinanceAction, id = "", quantity = 0, quote = 0) {
    const request = nextFinanceRequest();
    trigger(group, "chaosOrder", id, quantity, quote, kind + ":" + request);
    return request;
}

export function positionOpeningDebit(position: RiskPosition) {
    return position.openingDebit ?? Math.max(0, position.equity - position.pnl);
}

function commissionFor(value: number, commissionBps: number) {
    return Math.floor((value * commissionBps + 5000) / 10000);
}

export function issueUnitWhole(price: number) {
    return Math.floor((price + 50) / 100);
}

export function orderAmounts(shares: number, price: number, commissionBps: number, action: OrderAction) {
    const value = shares * price;
    const loan = action === FinanceAction.Margin ? Math.floor(value / 2) : 0;
    const commission = commissionFor(value, commissionBps);
    const issueValue = shares * issueUnitWhole(price) * 100;
    const debit = action === FinanceAction.Issue ? issueValue : value - loan + commission;
    return { value, loan, commission, debit };
}

export function affordableMarginShares(state: FinanceState, price: number, commissionBps: number) {
    if (state.pendingCredit > 0 || price <= 0) return 0;
    let low = 0;
    let high = state.shareLimit;
    while (low < high) {
        const shares = Math.ceil((low + high) / 2);
        const { debit } = orderAmounts(shares, price, commissionBps, FinanceAction.Margin);
        if (debit <= state.available) low = shares;
        else high = shares - 1;
    }
    return low;
}

export function affordableShortShares(state: FinanceState, price: number, commissionBps: number) {
    if (state.pendingCredit > 0 || price <= 0) return 0;
    let low = 0;
    let high = state.shareLimit;
    while (low < high) {
        const shares = Math.ceil((low + high) / 2);
        const { debit } = orderAmounts(shares, price, commissionBps, FinanceAction.Short);
        if (debit <= state.available) low = shares;
        else high = shares - 1;
    }
    return low;
}

export function liquidationPrice(shares: number, entryPrice: number, isShort: boolean, commissionBps: number, financeFeeBps = 50) {
    if (shares <= 0 || entryPrice <= 0) return 0;
    const notional = shares * entryPrice;
    const loan = isShort ? 0 : Math.floor(notional / 2);
    const financeFee = isShort ? commissionFor(notional, financeFeeBps) : commissionFor(loan, financeFeeBps);
    const escrow = isShort ? notional * 2 : 0;

    const needsLiquidation = (price: number) => {
        const value = shares * price;
        const fee = commissionFor(value, commissionBps);
        let credit: number;
        if (isShort) {
            credit = Math.max(0, escrow - (value + fee + financeFee));
        } else {
            const avail = Math.max(0, value - fee);
            credit = avail - Math.min(avail, loan + financeFee);
        }
        return credit * 4 <= value;
    };

    if (!isShort) {
        let low = 0;
        let high = Math.max(1, entryPrice * 2);
        while (low < high) {
            const mid = Math.ceil((low + high) / 2);
            if (needsLiquidation(mid)) low = mid;
            else high = mid - 1;
        }
        return low;
    }

    let low = 1;
    let high = Math.max(1, entryPrice * 4);
    while (low < high) {
        const mid = Math.floor((low + high) / 2);
        if (needsLiquidation(mid)) high = mid;
        else low = mid + 1;
    }
    return low;
}

export function liquidationDistancePercent(currentPrice: number, liqPrice: number) {
    if (currentPrice <= 0 || liqPrice <= 0) return 0;
    return (liqPrice / currentPrice - 1) * 100;
}

function positionFinanceFee(shares: number, entryPrice: number, isShort: boolean, financeFeeBps = 50) {
    const notional = shares * entryPrice;
    const loan = isShort ? 0 : Math.floor(notional / 2);
    return isShort ? commissionFor(notional, financeFeeBps) : commissionFor(loan, financeFeeBps);
}

function useChaosReceipt() {
    const t = useMarketText();
    const receipt = useValue(receiptBinding) || "";
    const [request, setRequest] = useState(0);
    const [timedOut, setTimedOut] = useState(false);
    const hasReceipt = request !== 0 && receipt.startsWith(request + "|");
    const busy = request !== 0 && !hasReceipt && !timedOut;

    useEffect(() => {
        if (!busy) return;
        const timeout = setTimeout(() => setTimedOut(true), 8_000);
        return () => clearTimeout(timeout);
    }, [busy, request]);

    const receiptText = hasReceipt ? receipt.slice(receipt.indexOf("|") + 1) : "";
    const feedback = busy ? t("等待回执…", "Waiting for receipt…")
        : timedOut && !hasReceipt ? t("暂未收到回执，请先核对余额和仓位。", "No receipt yet. Check your balance and positions before retrying.")
        : receiptText;

    function dispatch(kind: FinanceAction, id = "", quantity = 0, quote = 0) {
        if (busy) return false;
        setTimedOut(false);
        setRequest(sendChaosOrder(kind, id, quantity, quote));
        return true;
    }

    function clear() {
        if (!busy) {
            setRequest(0);
            setTimedOut(false);
        }
    }

    return { busy, timedOut: timedOut && !hasReceipt, feedback, dispatch, clear };
}

function HelpBadge({ tip }: { tip: string }) {
    return <Tooltip tooltip={tip}>
        <span className="csm-listing-help" role="img" aria-label={tip} tabIndex={0}>?</span>
    </Tooltip>;
}

const riskAllocations = [25, 50, 100] as const;

export function RiskOrderSection({ mode, listing, state, position, cash, commissionBps, formatMoney, modeSwitcher }: {
    mode: "margin" | "short";
    listing: RiskListing;
    state: FinanceState;
    position?: RiskPosition;
    cash: number;
    commissionBps: number;
    formatMoney: (cents: number) => string;
    modeSwitcher: React.ReactNode;
}) {
    const t = useMarketText();
    const { busy, feedback, dispatch, clear } = useChaosReceipt();
    const [amount, setAmount] = useState("1");
    const [allocation, setAllocation] = useState<number | null>(null);

    useEffect(() => {
        setAmount("1");
        setAllocation(null);
        clear();
    }, [listing.id, mode]);

    const feeBps = state.financeFeeBps ?? 50;
    const feePct = (feeBps / 100).toFixed(2);
    const highDebtFee = feeBps > 50;
    const isMargin = mode === "margin";
    const managingPosition = position !== undefined && position.isShort === !isMargin;
    const action = isMargin ? FinanceAction.Margin : FinanceAction.Short;
    const quote = listing.price;
    const maxShares = listing.active
        ? (isMargin ? affordableMarginShares(state, quote, commissionBps) : affordableShortShares(state, quote, commissionBps))
        : 0;
    const quantity = /^[1-9]\d*$/.test(amount) ? Number(amount) : 0;
    const validShares = quantity > 0 && quantity <= state.shareLimit;
    const amounts = orderAmounts(validShares ? quantity : 0, quote, commissionBps, action);
    const previewLiq = validShares ? liquidationPrice(quantity, quote, !isMargin, commissionBps, feeBps) : 0;

    const marginTip = t("最高 2 倍杠杆：自付 50% 本金，其余 50% 由券商授信垫资。平仓归还本金并按当前市政信用费率收取 {0}% 融资费（城市高负债会推高费率）；跌破强平价将触发强平。",
        "Up to 2× leverage: pay 50% and finance 50% via broker credit. Closing repays principal plus a {0}% fee tied to municipal debt; hitting the liquidation price forces settlement.", feePct);
    const shortTip = t("看跌做空：股价越低赚得越多，上涨则会亏损。开仓锁定等额保证金，平仓按开仓额收 {0}% 借券费（城市高负债会推高费率）；涨破强平价将触发强平。",
        "Profit when price drops; lose when it rises. Locks equal collateral, charges {0}% of opening value on close (linked to municipal debt), and liquidates above the liquidation price.", feePct);

    const problem = !listing.active ? t("该股票当前停牌或尚未开盘。", "This stock is halted or awaiting its opening quote.")
        : position && !managingPosition ? t("该股已有另一种风险仓位，请先结清。", "Close the existing risk position on this stock first.")
        : !validShares ? t("请输入 1 至 {0} 股。", "Enter 1 to {0} shares.", state.shareLimit.toLocaleString())
        : state.pendingCredit > 0 ? t("请先在资金划转中腾出账户余额，待平仓款到账后再开仓。", "Free account headroom for pending settlements before opening.")
        : amounts.debit > state.available ? t("可用保证金不足（当前可用 {0}）。", "Eligible cash is insufficient ({0} available).", formatMoney(state.available))
        : "";

    if (managingPosition && position) {
        const debit = positionOpeningDebit(position);
        const returnPct = debit > 0 ? ((position.pnl / debit) * 100).toFixed(2) : "0.00";
        const signedPct = `${position.pnl > 0 ? "+" : ""}${returnPct}%`;
        const signedPnl = `${position.pnl > 0 ? "+" : ""}${formatMoney(position.pnl)}`;
        const liq = liquidationPrice(position.shares, position.entry, position.isShort, commissionBps, feeBps);
        const dist = liquidationDistancePercent(quote, liq);
        const nearLiq = listing.active && liq > 0 && Math.abs(dist) < 15;
        const feeEst = positionFinanceFee(position.shares, position.entry, position.isShort, feeBps);
        const detailTip = position.isShort
            ? t("开仓保证金+佣金 {0} · 托管总额 {1} · 预估借券费 {2}",
                "Opening collateral & fee {0} · Total escrow {1} · Est. borrow fee {2}",
                formatMoney(debit), formatMoney(position.escrow), formatMoney(feeEst))
            : t("自付本金+佣金 {0} · 借入本金 {1} · 预估融资费 {2}",
                "Paid margin & fee {0} · Loan principal {1} · Est. finance fee {2}",
                formatMoney(debit), formatMoney(position.debt), formatMoney(feeEst));
        const pnlTone = position.pnl < 0 ? "csm-down" : position.pnl > 0 ? "csm-up" : "";
        const closeButtonLabel = !position.canClose ? t("停牌冻结", "Halted")
            : !listing.active ? t("折价清算", "Liquidate")
            : t("一键平仓", "Close position");

        return <>
            <div className="csm-ticket-head">
                {modeSwitcher}
                <div className="csm-ticket-meta">
                    <span className="csm-badge" data-tone={position.canClose ? "active" : "warning"}>
                        {position.isShort ? t("做空", "Short") : t("2×融资", "2× Margin")}{listing.active ? "" : t(" · 停牌", " · Halted")}
                    </span>
                    <span className="csm-ticket-meta-item">{t("{0} 股 · 开仓 {1}", "{0} sh · Entry {1}", position.shares.toLocaleString(), formatMoney(position.entry))}</span>
                    <strong className={`csm-ticket-meta-item ${pnlTone}`}>{`${signedPnl} (${signedPct})`}</strong>
                </div>
            </div>
            <div className="csm-order">
                <div className="csm-risk-close-metrics">
                    <div className="csm-risk-metric-item">
                        <small>{position.isShort ? t("投入保证金", "Collateral paid") : t("自付本金", "Self-paid")}</small>
                        <span className="csm-chaos-inline-stat"><strong>{formatMoney(debit)}</strong><HelpBadge tip={detailTip} /></span>
                    </div>
                    {!position.isShort && <div className="csm-risk-metric-item">
                        <small>{t("券商垫资", "Broker credit")}</small>
                        <strong>{formatMoney(position.debt)}</strong>
                    </div>}
                    <div className="csm-risk-metric-item">
                        <small>{t("强平参考价", "Liq. price")}</small>
                        <strong data-tone={nearLiq ? "warning" : undefined}>{liq > 0 ? formatMoney(liq) : "—"}</strong>
                    </div>
                </div>
                <div className="csm-order-total">
                    <div className="csm-order-total-line">
                        <small>{t("预计平仓到账", "Est. credit")}</small>
                        <strong>{formatMoney(position.equity)}</strong>
                    </div>
                    <small className="csm-order-fee">
                        {!position.canClose ? t("停牌暂不可平仓", "Frozen while halted")
                            : !listing.active ? t("按停牌残值折算", "Halted recovery value")
                            : t("已扣佣金与 {0}% 费用", "Net of fee & {0}% charge", feePct)}
                    </small>
                </div>
                <button className="csm-submit csm-button csm-button--primary" data-action="close" type="button"
                    disabled={busy || !position.canClose}
                    onClick={() => dispatch(FinanceAction.Close, listing.id, 0, quote)}>
                    {busy ? t("等待回执", "Waiting") : closeButtonLabel}
                </button>
            </div>
            <div className="csm-allocations csm-risk-foot-note">
                {!position.canClose
                    ? <small>{t("停牌冻结中，复牌或满足停牌清算条件后可平仓。", "Position frozen until trading resumes or liquidation opens.")}</small>
                    : !listing.active
                        ? <small data-tone="warning">{t("已满足停牌清算条件，可立即清算或继续等待复牌。", "Eligible for halted liquidation, or keep waiting for trading to resume.")}</small>
                        : <small data-tone={nearLiq ? "warning" : undefined}>
                            {t("现价 {0} · 距强平 {1} ({2}%)", "Price {0} · Distance to liq. {1} ({2}%)",
                                formatMoney(quote), formatMoney(liq), (dist > 0 ? "+" : "") + dist.toFixed(1))}
                        </small>}
            </div>
            <div className="csm-order-feedback" role="status">
                {feedback ? <div className="csm-feedback-ok">{feedback}</div> : null}
            </div>
        </>;
    }

    function applyAllocation(percent: number) {
        if (maxShares < 1) return;
        const target = percent === 100 ? maxShares : Math.max(1, Math.floor((maxShares * percent) / 100));
        setAllocation(percent);
        setAmount(String(target));
        clear();
    }

    return <>
        <div className="csm-ticket-head">
            {modeSwitcher}
            <div className="csm-ticket-meta">
                {isMargin ? <>
                    <span>{t("2× 券商授信 · 最多可融 {0} 股", "2× Broker credit · Max {0} sh", maxShares.toLocaleString())}</span>
                    {highDebtFee && <span className="csm-badge csm-ticket-meta-item" data-tone="warning">{t("高负债费率 {0}%", "Debt fee {0}%", feePct)}</span>}
                    <HelpBadge tip={marginTip} />
                </> : <>
                    <span>{t("看跌做空 · 最多可空 {0} 股", "Bearish · Max {0} sh", maxShares.toLocaleString())}</span>
                    {highDebtFee && <span className="csm-badge csm-ticket-meta-item" data-tone="warning">{t("高负债费率 {0}%", "Debt fee {0}%", feePct)}</span>}
                    <HelpBadge tip={shortTip} />
                </>}
            </div>
        </div>
        <div className="csm-order">
            <label>{t("股数", "Shares")}
                <input className="csm-input" type="text" inputMode="numeric" maxLength={String(state.shareLimit).length}
                    value={amount} disabled={busy}
                    onChange={event => {
                        setAmount(event.target.value);
                        setAllocation(null);
                        clear();
                    }} />
            </label>
            <div className="csm-order-total">
                <div className="csm-order-total-line">
                    <small>{isMargin ? t("自付本金", "Margin paid") : t("锁定保证金", "Collateral")}</small>
                    <strong>{validShares ? formatMoney(amounts.debit) : "—"}</strong>
                </div>
                <small className="csm-order-fee">
                    {validShares
                        ? isMargin
                            ? t("借入 {0} · 强平 {1}", "Borrow {0} · Liq. {1}", formatMoney(amounts.loan), formatMoney(previewLiq))
                            : t("含佣金 {0} · 强平 {1}", "Incl. fee {0} · Liq. {1}", formatMoney(amounts.commission), formatMoney(previewLiq))
                        : t("平仓费率 {0}%", "{0}% finance fee on close", feePct)}
                </small>
            </div>
            <button className="csm-submit csm-button csm-button--primary" data-action={isMargin ? "buy" : "sell"} type="button"
                disabled={busy || Boolean(problem)}
                onClick={() => dispatch(action, listing.id, quantity, quote)}>
                {busy ? t("等待回执", "Waiting") : isMargin ? t("确认融资做多", "Confirm margin buy") : t("确认借券做空", "Confirm short sell")}
            </button>
        </div>
        <div className="csm-allocations" role="group" aria-label={t("快捷仓位", "Quick size")}>
            {riskAllocations.map(pct => <button className="csm-button csm-ghost" key={pct} type="button"
                aria-pressed={allocation === pct} disabled={busy || !listing.active || maxShares < 1}
                onClick={() => applyAllocation(pct)}>{pct === 100 ? t("最大", "Max") : `${pct}%`}</button>)}
            <small>{t("平仓费率 {0}%", "{0}% fee on close", feePct)}</small>
            {state.available < cash && <span className="csm-chaos-inline-stat">
                <small>{t("· 可用保证金 {0}", "· Eligible {0}", formatMoney(state.available))}</small>
                <HelpBadge tip={t("不包含旧版赠送本金。", "Excludes legacy starting funds.")} />
            </span>}
        </div>
        <div className="csm-order-feedback" role="status">
            <div className={`csm-chaos-feedback-line${feedback ? " csm-feedback-ok" : problem ? " csm-feedback-warn" : ""}`}>
                <span>{feedback || problem}</span>
            </div>
        </div>
    </>;
}

export function ShareIssuePanel({ listing, state, formatMoney }: {
    listing: RiskListing;
    state?: FinanceState;
    formatMoney: (cents: number) => string;
}) {
    const t = useMarketText();
    const issue = useJsonValue(issueBinding);
    const { busy, feedback, dispatch, clear } = useChaosReceipt();
    const [open, setOpen] = useState(false);
    const [amount, setAmount] = useState("10");

    if (!state?.ready || !state.finite) return null;

    const issuePresets = state.shareLimit <= 2_000 ? [10, 50, 100] : state.shareLimit <= 10_000 ? [50, 200, 500] : [200, 1_000, 2_500];

    const alreadyIssued = (state.issuedTickers ?? []).includes(listing.ticker);
    const unitWhole = issueUnitWhole(listing.price);
    const unitCents = unitWhole * 100;
    const maxOrderCents = Math.min(state.issueCap * 100, state.available);
    const maxIssueShares = unitCents > 0 ? Math.min(state.shareLimit, Math.floor(maxOrderCents / unitCents)) : 0;
    const quantity = /^[1-9]\d*$/.test(amount) ? Number(amount) : 0;
    const validShares = quantity > 0 && quantity <= state.shareLimit;
    const issueCostCents = validShares ? quantity * unitCents : 0;
    const checkedIssue = issue?.id === listing.id && issue?.shares === quantity && issue?.quote === listing.price ? issue : null;

    const problem = !listing.active ? t("该企业当前停牌，暂不可认购增发。", "Halted listings cannot issue shares.")
        : alreadyIssued ? t("本月已认购过该企业增发，下个游戏月可再次认购。", "Already subscribed this month. Available again next game month.")
        : !validShares ? t("请输入 1 至 {0} 股。", "Enter 1 to {0} shares.", state.shareLimit.toLocaleString())
        : issueCostCents > state.issueCap * 100 ? t("超过单笔增发上限 {0}。", "Exceeds single-issue cap of {0}.", formatMoney(state.issueCap * 100))
        : issueCostCents > state.available ? t("可用资金不足（当前可划转 {0}）。", "Eligible cash is insufficient ({0} available).", formatMoney(state.available))
        : "";

    const toggleSummary = !listing.active ? t("停牌不可认购", "Halted")
        : alreadyIssued ? t("本月已认购", "Subscribed this month")
        : t("本月可认购 · 联合注资全品牌", "Available · Multi-branch");

    return <div className="csm-relief-panel" data-expanded={open}>
        <button className="csm-relief-toggle csm-button csm-ghost" type="button" aria-expanded={open}
            onClick={() => setOpen(value => !value)}>
            {t("企业增发", "Share issue")}<i aria-hidden="true" />
            {!open && <small>{toggleSummary}</small>}
        </button>
        {open && <section className="csm-relief-ticket csm-surface" aria-label={t("企业增发认购", "Company share issue")}>
            <small>{t("每股 {0} 认购新股（计入现货持仓），认购款按经营额度联合拨入该品牌各营业点现金；每月每家限 1 次。",
                "Subscribe at {0}/share (added to spot holdings). Proceeds distribute across the brand's branches by capacity; once per month.",
                formatMoney(unitCents))}</small>
            <label>{t("认购股数", "Shares to subscribe")}
                <input className="csm-input" type="text" inputMode="numeric" maxLength={String(state.shareLimit).length}
                    value={amount} disabled={busy || !listing.active || alreadyIssued}
                    onChange={event => { setAmount(event.target.value); clear(); }} />
            </label>
            <div className="csm-issue-presets" role="group" aria-label={t("快捷股数", "Quick share counts")}>
                {issuePresets.map(preset => <button key={preset} className="csm-button csm-ghost" type="button"
                    aria-pressed={quantity === preset}
                    disabled={busy || !listing.active || alreadyIssued || preset > maxIssueShares}
                    onClick={() => { setAmount(String(preset)); clear(); }}>{preset}</button>)}
                <button className="csm-button csm-ghost" type="button"
                    aria-pressed={maxIssueShares > 0 && quantity === maxIssueShares}
                    disabled={busy || !listing.active || alreadyIssued || maxIssueShares < 1}
                    onClick={() => { setAmount(String(maxIssueShares)); clear(); }}>{t("最大", "Max")}</button>
                <small>{t("预计认购 {0}", "Total {0}", validShares ? formatMoney(issueCostCents) : "—")}</small>
            </div>
            {checkedIssue?.target && <div className="csm-relief-target" title={checkedIssue.target}>
                {t("受资营业点：{0}", "Recipient branch: {0}", checkedIssue.target)}
            </div>}
            <div className="csm-relief-sources">
                <div>
                    <button className="csm-button csm-button--primary" data-action="fund" type="button"
                        disabled={busy || Boolean(problem)}
                        onClick={() => {
                            if (!checkedIssue?.target) trigger(group, "chaosPreviewIssue", listing.id, quantity, listing.price);
                            else dispatch(FinanceAction.Issue, listing.id, quantity, listing.price);
                        }}>
                        {busy ? t("正在认购…", "Subscribing…")
                            : checkedIssue?.target ? t("确认注资并认购", "Confirm & fund")
                            : t("核对受资营业点", "Check recipient")}
                    </button>
                </div>
            </div>
            <div className={`csm-relief-status${feedback ? " csm-feedback-ok" : (problem || checkedIssue?.error) ? " csm-feedback-warn" : ""}`} role="status">
                {feedback || problem || checkedIssue?.error || ""}
            </div>
        </section>}
    </div>;
}

export function RegulatoryInquiryBanner({ regulatory, formatMoney }: {
    regulatory: RegulatoryState;
    formatMoney: (cents: number) => string;
}) {
    const t = useMarketText();
    const { busy, feedback, dispatch } = useChaosReceipt();

    return <section className="csm-inquiry-banner" role="alert" aria-label={t("监管问询通告", "Regulatory inquiry notice")}>
        <div className="csm-inquiry-copy">
            <strong>{t("监管问询 · 暂限新开买仓（卖出与平仓不受影响）", "Regulatory inquiry · New buys paused (selling & closing remain open)")}</strong>
            <small>{feedback || t("调税前后出现大额同向交易引发审查。可低调认罚结案，或开发布会硬刚（半价罚款，全城情绪受挫并遭市民热议）。",
                "Heavy trades near municipal tax changes triggered an audit. Quietly pay the fine, or hold a defiant press conference (half fine, market mood hit).")}</small>
        </div>
        <div className="csm-inquiry-actions">
            <button className="csm-button csm-button--primary" type="button" disabled={busy}
                onClick={() => dispatch(FinanceAction.SettleInquiry)}>
                {t("低调认罚（{0}）", "Settle quietly ({0})", formatMoney(regulatory.pendingFine))}
            </button>
            <button className="csm-button" type="button" disabled={busy}
                onClick={() => dispatch(FinanceAction.DefyInquiry)}>
                {t("发布会硬刚：纯属巧合（{0}）", "Press conference: coincidence! ({0})", formatMoney(regulatory.defyFine))}
            </button>
        </div>
    </section>;
}
