import { bindValue, trigger, useValue } from "cs2/api";
import { Tooltip } from "cs2/ui";
import React, { useEffect, useState } from "react";
import { stageLabel } from "./GrowthChart";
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
    cash: number;
    loans: number;
    accounts: number;
    forfeited: number;
    investing: boolean;
    notice: string;
    residentSettlement?: { contributed: number; redeemed: number; redemptions: number; forfeitures: number };
    positions: RiskPosition[];
    shareLimit: number;
    issueCap: number;
    reserve: number;
    maxContribution: number;
    contributionPercent: number;
    capitalLimit?: number;
    stage?: number;
    insolvent: boolean;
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

export enum FinanceAction { Margin = 1, Short, Close, Issue, EnableFund, StopFund, SettleInquiry, DefyInquiry, StabilizeMarket }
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
    if (!state.investing || state.pendingCredit > 0 || price <= 0) return 0;
    let low = 0;
    let high = state.shareLimit;
    while (low < high) {
        const shares = Math.ceil((low + high) / 2);
        const { loan, debit } = orderAmounts(shares, price, commissionBps, FinanceAction.Margin);
        if (loan <= state.cash && debit <= state.available) low = shares;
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

export function liquidationPrice(shares: number, entryPrice: number, isShort: boolean, commissionBps: number) {
    if (shares <= 0 || entryPrice <= 0) return 0;
    const notional = shares * entryPrice;
    const loan = isShort ? 0 : Math.floor(notional / 2);
    const financeFee = isShort ? Math.floor((notional + 100) / 200) : Math.floor((loan + 100) / 200);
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

function positionFinanceFee(shares: number, entryPrice: number, isShort: boolean) {
    const notional = shares * entryPrice;
    const loan = isShort ? 0 : Math.floor(notional / 2);
    return isShort ? Math.floor((notional + 100) / 200) : Math.floor((loan + 100) / 200);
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

export function ResidentFundPanel({ state, formatMoney, openRiskPortfolio }: {
    state?: FinanceState;
    formatMoney: (cents: number) => string;
    openRiskPortfolio: () => void;
}) {
    const t = useMarketText();
    const { busy, timedOut, feedback, dispatch } = useChaosReceipt();

    if (!state?.ready) return <p className="csm-empty">{t("等待第一轮经营采样。", "Waiting for the first business sample.")}</p>;
    if (!state.finite) return <p className="csm-empty">{t("居民资金池与杠杆交易需要普通资金档。", "The resident fund and margin trading require a finite-money save.")}</p>;

    const poolStatus = state.insolvent
        ? { label: t("无可赎回资产", "No redeemable assets"), tone: "loss" as const }
        : state.investing && state.loans > 0
            ? { label: t("放贷中 · 暂停新募集", "Lending · paused"), tone: "warning" as const }
            : state.investing
                ? { label: t("募集开放中", "Open"), tone: "active" as const }
                : state.accounts > 0 && state.loans > 0
                    ? { label: t("待还贷后赎回", "Awaiting repayment"), tone: "warning" as const }
                    : state.accounts > 0
                        ? { label: t("赎回进行中", "Redeeming"), tone: "active" as const }
                        : { label: t("未开放", "Closed"), tone: undefined };

    const statusDescription = state.insolvent
        ? t("资金池资产已耗尽。请先停止募集，待完成现有份额结算后再重新开放。",
            "The fund has no recoverable assets. Stop contributions and settle existing units before reopening.")
        : state.investing && state.loans > 0
            ? t("当前存在未还融资借款，系统已暂停吸纳新居民资金。全部融资仓位平仓还款后，募集会自动恢复。",
                "New resident contributions pause while margin loans are open. Contributions resume automatically once all loans are repaid.")
            : state.investing
                ? t("每轮经营采样会从符合条件的本地家庭抽取一小部分超额储蓄入池，为你提供 2 倍杠杆资金。",
                    "Each business sample draws a capped share of eligible households' surplus cash into the pool for 2× margin loans.")
                : state.accounts > 0 && state.loans > 0
                    ? t("已停止募集。还有 {0} 在贷本金尚未归还，全部融资仓位平仓后将分批退还给居民。",
                        "Contributions are stopped. {0} in loans remains outstanding; redemptions begin in batches after all loans settle.",
                        formatMoney(state.loans))
                    : state.accounts > 0
                        ? t("已停止募集且无在贷借款，系统正分批将资金退还给参与家庭。",
                            "Contributions are stopped and all loans are settled. Funds are being redeemed to participating households in batches.")
                        : t("开放后，系统会在后续采样中按规则向本地家庭募集资金供融资买入使用。资金用于放贷可能亏损。",
                            "Once open, future samples collect surplus savings from local households for margin lending. Lending can lose principal.");

    const fundAction = state.investing ? FinanceAction.StopFund : FinanceAction.EnableFund;
    const forfeitedTip = t("已搬离城市的家庭会失去赎回权，其份额对应的可贷资金留在池中继续运作。",
        "Departed households forfeit redemption rights; the cash backing their units stays in the pool for lending.");

    return <section className="csm-chaos" aria-label={t("居民资金池", "Resident fund")}>
        <div className="csm-chaos-summary csm-stat-group">
            <FinanceMetric label={t("可贷现金", "Available to lend")} value={formatMoney(state.cash)} tone="csm-chaos-highlight" />
            <FinanceMetric label={t("在贷本金", "Loans outstanding")} value={formatMoney(state.loans)} />
            <FinanceMetric label={t("参与家庭", "Participating households")} value={state.accounts.toLocaleString()} />
            <div className="csm-chaos-fund-status">
                <small>{t("资金池状态", "Pool status")}</small>
                <span className="csm-badge" data-tone={poolStatus.tone}>{poolStatus.label}</span>
            </div>
        </div>
        <div className="csm-chaos-pool">
            <section className="csm-chaos-pool-controls csm-surface">
                <h2>{t("募集与赎回", "Contributions and redemptions")}</h2>
                <p>{statusDescription}</p>
                <div className="csm-chaos-pool-actions">
                    <button className={state.investing ? "csm-button csm-ghost csm-ghost-outlined" : "csm-button csm-button--primary"} type="button" disabled={busy}
                        onClick={() => dispatch(fundAction)}>
                        {state.investing ? t("停止募集并安排赎回", "Stop & arrange redemptions") : t("开放居民资金池", "Open resident fund")}
                    </button>
                    {state.loans > 0 && <button className="csm-button csm-ghost csm-ghost-outlined" type="button" onClick={openRiskPortfolio}>
                        {t("查看在贷融资仓位", "View margin positions")}
                    </button>}
                </div>
                {feedback && <div className={`csm-status${timedOut ? " csm-feedback-warn" : " csm-feedback-ok"}`} role="status">{feedback}</div>}
            </section>
            <div className="csm-chaos-pool-activity">
                <section className="csm-chaos-card csm-surface">
                    <h3>{t("最近一轮变动", "Latest activity")}</h3>
                    {state.residentSettlement ? <p>{t("入池 {0} · 赎回 {1} 户 / {2} · 离城注销 {3} 户",
                        "{0} contributed · {1} households redeemed {2} · {3} departed",
                        formatMoney(state.residentSettlement.contributed), state.residentSettlement.redemptions,
                        formatMoney(state.residentSettlement.redeemed), state.residentSettlement.forfeitures)}</p>
                        : <p>{t("暂无募集或赎回记录。", "No contribution or redemption activity yet.")}</p>}
                    {state.forfeited > 0 && <p className="csm-chaos-inline-stat">
                        <span>{t("离城留存资金 {0}", "Retained from departed households {0}", formatMoney(state.forfeited))}</span>
                        <HelpBadge tip={forfeitedTip} />
                    </p>}
                    {state.pendingCredit > 0 && <p className="csm-feedback-warn">{t("待到账平仓款 {0}（投资账户腾出余额上限后自动入账）",
                        "{0} in pending settlement (credits automatically once account headroom opens)",
                        formatMoney(state.pendingCredit))}</p>}
                </section>
                <section className="csm-chaos-card csm-surface">
                    <h3>{t("募集规则", "Fund rules")}</h3>
                    <div className="csm-chaos-rules-list">
                        <div className="csm-chaos-rule-row"><span>{t("单户投入", "Contribution")}</span><strong>{t("超额储蓄的 {0}%（单户上限 {1}）", "{0}% of surplus (max {1}/household)",
                            state.contributionPercent, formatMoney(state.maxContribution * 100))}</strong></div>
                        <div className="csm-chaos-rule-row"><span>{t("家庭备用金", "Household reserve")}</span><strong>{t("{0} 与上日消费 7 倍中较高者", "Greater of {0} or 7× yesterday's spending",
                            formatMoney(state.reserve * 100))}</strong></div>
                        <div className="csm-chaos-rule-row"><span>{t("资金池 / 单票杠杆上限", "Pool / Per-stock cap")}</span><strong>{t("{0} · {1} 股", "{0} · {1} sh",
                            formatMoney(state.capitalLimit ?? 200_000_000), state.shareLimit.toLocaleString())}</strong></div>
                        <div className="csm-chaos-rule-row"><span>{t("金融阶段", "Exchange tier")}</span><strong>{t("{0}（随城市发展自动扩容）", "{0} (scales automatically)", stageLabel(t, state.stage ?? 0))}</strong></div>
                    </div>
                </section>
            </div>
        </div>
    </section>;
}

const riskAllocations = [25, 50, 100] as const;

export function RiskOrderSection({ mode, listing, state, position, cash, commissionBps, formatMoney, openFund, modeSwitcher }: {
    mode: "margin" | "short";
    listing: RiskListing;
    state: FinanceState;
    position?: RiskPosition;
    cash: number;
    commissionBps: number;
    formatMoney: (cents: number) => string;
    openFund: () => void;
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
    const previewLiq = validShares ? liquidationPrice(quantity, quote, !isMargin, commissionBps) : 0;

    const marginTip = t("最高 2 倍杠杆：自付 50% 本金，其余 50% 向居民资金池借入。平仓归还本金并收 0.5% 融资费；跌破强平价将触发强平。",
        "Up to 2× leverage: pay 50% and borrow 50% from the resident fund. Closing repays principal plus a 0.5% fee; hitting the liquidation price forces settlement.");
    const shortTip = t("看跌做空：股价越低赚得越多，上涨则会亏损。开仓锁定等额保证金，平仓按开仓额收 0.5% 借券费；涨破强平价将触发强平。",
        "Profit when price drops; lose when it rises. Locks equal collateral, charges 0.5% of opening value on close, and liquidates above the liquidation price.");

    const problem = !listing.active ? t("该股票当前停牌或尚未开盘。", "This stock is halted or awaiting its opening quote.")
        : position && !managingPosition ? t("该股已有另一种风险仓位，请先结清。", "Close the existing risk position on this stock first.")
        : !validShares ? t("请输入 1 至 {0} 股。", "Enter 1 to {0} shares.", state.shareLimit.toLocaleString())
        : isMargin && !state.investing ? t("居民资金池未开放，无法借入资金。", "Resident fund is closed. Open it to borrow for margin.")
        : state.pendingCredit > 0 ? t("请先在资金划转中腾出账户余额，待平仓款到账后再开仓。", "Free account headroom for pending settlements before opening.")
        : amounts.debit > state.available ? t("可用保证金不足（当前可用 {0}）。", "Eligible cash is insufficient ({0} available).", formatMoney(state.available))
        : isMargin && amounts.loan > state.cash ? t("居民池可贷现金不足，当前最多可融 {0} 股。", "Insufficient resident fund liquidity (up to {0} shares).", maxShares.toLocaleString())
        : "";

    if (managingPosition && position) {
        const debit = positionOpeningDebit(position);
        const returnPct = debit > 0 ? ((position.pnl / debit) * 100).toFixed(2) : "0.00";
        const signedPct = `${position.pnl > 0 ? "+" : ""}${returnPct}%`;
        const signedPnl = `${position.pnl > 0 ? "+" : ""}${formatMoney(position.pnl)}`;
        const liq = liquidationPrice(position.shares, position.entry, position.isShort, commissionBps);
        const dist = liquidationDistancePercent(quote, liq);
        const nearLiq = listing.active && liq > 0 && Math.abs(dist) < 15;
        const feeEst = positionFinanceFee(position.shares, position.entry, position.isShort);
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
                        <small>{t("投入保证金", "Margin paid")}</small>
                        <span className="csm-chaos-inline-stat"><strong>{formatMoney(debit)}</strong><HelpBadge tip={detailTip} /></span>
                    </div>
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
                            : t("已扣佣金与 0.5% 费用", "Net of fee & 0.5% charge")}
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

    const needFundOpen = isMargin && !state.investing;
    return <>
        <div className="csm-ticket-head">
            {modeSwitcher}
            <div className="csm-ticket-meta">
                {needFundOpen ? <>
                    <span data-tone="warning">{t("居民资金池未开放", "Resident fund closed")}</span>
                    <button className="csm-button csm-ghost csm-inline-action" type="button" onClick={openFund}>{t("去开放", "Open fund")}</button>
                </> : isMargin ? <>
                    <span>{t("可贷 {0} · 最多可融 {1} 股", "Pool {0} · Max {1} sh", formatMoney(state.cash), maxShares.toLocaleString())}</span>
                    <HelpBadge tip={marginTip} />
                </> : <>
                    <span>{t("看跌做空 · 最多可空 {0} 股", "Bearish · Max {0} sh", maxShares.toLocaleString())}</span>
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
                        : t("平仓费率 0.5%", "0.5% finance fee on close")}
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
            <small>{t("平仓费率 0.5%", "0.5% fee on close")}</small>
            {state.available < cash && <span className="csm-chaos-inline-stat">
                <small>{t("· 可用保证金 {0}", "· Eligible {0}", formatMoney(state.available))}</small>
                <HelpBadge tip={t("不包含旧版赠送本金。", "Excludes legacy starting funds.")} />
            </span>}
        </div>
        <div className="csm-order-feedback" role="status">
            <div className={`csm-chaos-feedback-line${feedback ? " csm-feedback-ok" : problem ? " csm-feedback-warn" : ""}`}>
                <span>{feedback || problem}</span>
                {!feedback && needFundOpen && <button className="csm-button csm-ghost csm-inline-action" type="button" onClick={openFund}>
                    {t("去开放居民资金池", "Open resident fund")}
                </button>}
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

function FinanceMetric({ label, value, tone = "" }: { label: string; value: string; tone?: string }) {
    return <div className="csm-stat">
        <small>{label}</small>
        <strong className={tone} title={value}>{value}</strong>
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
