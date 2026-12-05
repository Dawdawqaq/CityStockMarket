import { labelMonth } from "./GrowthChart";
import { useMarketText } from "./i18n";
import React, { useEffect, useRef, useState } from "react";
import { bindValue, trigger, useValue } from "cs2/api";
import { bindJsonValue, useJsonValue } from "./jsonBinding";

interface ReliefOffer {
    id: string;
    open: boolean;
    reason: string;
    target: string;
    used: number;
    slots: number;
    cooldownHours: number;
    remainingHours: number;
    globalCap: number;
    perSeat: number;
    effectiveJobs: number;
    branchLimit: number;
    companyRoom: number;
    treasuryBalance: number;
    investmentBalance: number;
    treasury: number;
    investment: number;
    receipt?: ReliefReceipt;
}

interface Operations { locations: number; workers: number; profit?: number }
interface ReliefReceipt {
    source: string; target: string; amount: number; before: number; after: number; workers: number; capacity: number;
    month: number; observedSamples: number; operating: boolean; currentCash?: number; baseline: Operations; current: Operations; turnaround?: boolean;
}

const group = "cityStockMarket";
const offerBinding = bindJsonValue<ReliefOffer>(group, "reliefOffer", {
    id: "", open: false, reason: "", target: "", used: 0, slots: 1, treasury: 0, investment: 0, cooldownHours: 24,
    remainingHours: 0, globalCap: 0, perSeat: 0, effectiveJobs: 0, branchLimit: 0, companyRoom: 0, treasuryBalance: 0, investmentBalance: 0
});
const receiptBinding = bindValue(group, "reliefStatus", "");
let sequence = 0;

export function ReliefPanel({ listingId, format }: { listingId: string; format: (amount: number) => string }) {
    const t = useMarketText();
    const [open, setOpen] = useState(false);
    const offer = useJsonValue(offerBinding);
    useEffect(() => {
        trigger(group, "selectRelief", listingId, open);
    }, [listingId, open]);
    useEffect(() => () => { trigger(group, "selectRelief", "", false); }, []);

    const currentOffer = offer.id === listingId ? offer : undefined;
    return <div className="csm-relief-panel" data-expanded={open}>
        <button className="csm-relief-toggle csm-button csm-ghost" type="button" aria-expanded={open} onClick={() => setOpen(value => !value)}>{t("定向投资", "Business funding")}<i aria-hidden="true" />
            {!open && currentOffer?.receipt && <small>{t("最近到账 {0}", "Last credited {0}", format(currentOffer.receipt.amount))}</small>}
        </button>
        {open && currentOffer?.receipt && <PaymentReceipt receipt={currentOffer.receipt} expanded={open} format={format} />}
        {open && <ReliefTicket listingId={listingId} offer={currentOffer?.open ? currentOffer : undefined} format={format} />}
    </div>;
}

function ReliefTicket({ listingId, offer, format }: { listingId: string; offer?: ReliefOffer; format: (amount: number) => string }) {
    const t = useMarketText();
    const receipt = useValue(receiptBinding);
    const [amount, setAmount] = useState("");
    const [pending, setPending] = useState(0);
    const [message, setMessage] = useState("");
    useEffect(() => setMessage(""), [t]);
    const pendingRef = useRef(0);

    useEffect(() => {
        if (!pending) return;
        const prefix = `${pending}|`;
        if (receipt.startsWith(prefix)) {
            pendingRef.current = 0;
            setPending(0);
            const status = receipt.slice(prefix.length);
            // 成功拨款统一由到账回执展示，状态区保留失败原因和当前冷却信息。
            setMessage(status.startsWith("已向 ") || status.startsWith("Funded ") ? "" : status);
            return;
        }
        const timeout = window.setTimeout(() => {
            pendingRef.current = 0;
            setPending(0);
            setMessage(t("未收到回执，请先核对资金余额与营业点。", "No receipt received. Check your balance and the business location before retrying."));
        }, 6000);
        return () => window.clearTimeout(timeout);
    }, [pending, receipt]);

    const value = Number(amount);
    const valid = /^\d+$/.test(amount) && Number.isSafeInteger(value) && value > 0;
    const canPay = (limit: number) => offer && !offer.reason && !pending && valid && value <= limit;
    const jobFormula = offer ? t("{0} 岗位 × {1}", "{0} jobs × {1}", offer.effectiveJobs, format(offer.perSeat)) : "";
    const amountProblem = !offer || amount.length === 0 ? "" : !valid ? t("请输入大于 0 的整元金额。", "Enter a positive whole amount.")
        : value > offer.branchLimit && offer.branchLimit < offer.globalCap ? t("超过该营业点当次额度 {0}（{1}）。", "Amount exceeds this location’s {0} limit ({1}).", format(offer.branchLimit), jobFormula)
        : value > offer.globalCap ? t("超过全局单笔上限 {0}。", "Amount exceeds the per-payment cap of {0}.", format(offer.globalCap))
        : value > offer.companyRoom ? t("超过企业现金可到账空间 {0}。", "Amount exceeds the company’s remaining cash capacity of {0}.", format(offer.companyRoom)) : "";

    function pay(fromTreasury: boolean) {
        if (!offer || pendingRef.current || !canPay(fromTreasury ? offer.treasury : offer.investment)) return;
        const request = ++sequence;
        pendingRef.current = request;
        setPending(request);
        setMessage("");
        trigger(group, "payRelief", listingId, value, fromTreasury, request);
    }

    return <section className="csm-relief-ticket csm-surface" aria-label={t("品牌定向投资", "Fund a business")}>
        {offer && <div className="csm-relief-meta"><small>{t("冷却名额 {0} / {1}", "Cooldown slots {0} / {1}", offer.used, offer.slots)}</small>
            <small>{t("拨付后冷却 {0} 游戏小时", "Cooldown after payment {0} game hours", offer.cooldownHours)}</small></div>}
        {offer && !offer.reason && <>
            <div className="csm-relief-target" title={offer.target}>{t("受助营业点：{0}", "Recipient location: {0}", offer.target || t("有有效亏损样本的本地营业点", "an eligible local location with a loss sample"))}</div>
            <small>{t("当次额度 {0} · {1}{2}", "Payment limit {0} · {1}{2}", format(offer.branchLimit), jobFormula, offer.effectiveJobs * offer.perSeat > offer.globalCap ? t("（受全局上限限制）", " (limited by global cap)") : "")}</small>
            <label>{t("拟拨付金额（整元）", "Payment amount (whole currency)")}<input className="csm-input" type="text" inputMode="numeric" maxLength={Math.max(6, String(offer.globalCap).length)} value={amount} disabled={pending !== 0}
                onChange={event => { setAmount(event.target.value); setMessage(""); }} /></label>
            {amountProblem && <small className="csm-relief-feedback csm-feedback-warn" role="status">{amountProblem}</small>}
            <div className="csm-relief-sources">
                <div><button className="csm-button csm-button--primary" data-action="fund" type="button" disabled={!canPay(offer.treasury)} onClick={() => pay(true)}>{t("从市财政拨付", "Pay from treasury")}</button>
                    <small>{t("最多 {0}", "Up to {0}", format(offer.treasury))}</small>
                    {!amountProblem && valid && value > offer.treasuryBalance && <small className="csm-relief-feedback csm-feedback-warn">{t("市财政余额不足。", "Insufficient treasury funds.")}</small>}</div>
                <div><button className="csm-button csm-button--primary" data-action="fund" type="button" disabled={!canPay(offer.investment)} onClick={() => pay(false)}>{t("从投资账户拨付", "Pay from investment account")}</button>
                    <small>{t("最多 {0}", "Up to {0}", format(offer.investment))}</small>
                    {!amountProblem && valid && value > offer.investmentBalance && <small className="csm-relief-feedback csm-feedback-warn">{t("投资账户可划回余额不足。", "Insufficient returnable investment cash.")}</small>}</div>
            </div>
        </>}
        <div className={`csm-relief-status${pending ? " csm-feedback-ok" : (message || offer?.reason) ? " csm-feedback-warn" : ""}`} role="status">
            {pending ? t("正在确认拨款…", "Confirming payment…") : message || (offer ? offer.reason : t("正在核对营业点…", "Checking locations…"))}
        </div>
    </section>;
}

function PaymentReceipt({ receipt, expanded, format }: { receipt: ReliefReceipt; expanded: boolean; format: (amount: number) => string }) {
    const t = useMarketText();
    const month = receipt.month ? labelMonth(t, receipt.month) : t("本次会话", "This session");
    const profit = (value?: number) => typeof value === "number" ? format(value) : t("缺样本", "No data");
    return <section className="csm-relief-receipt csm-surface" aria-label={t("最近拨款回执", "Last funding receipt")}>
        <div><strong>{t("已到账 {0}", "Credited {0}", format(receipt.amount))}</strong><small>{`${month} · ${receipt.source} → ${receipt.target || t("本地营业点", "Local location")}`}</small></div>
        <small>{t("企业现金 {0} → {1} · 拨付时在岗 {2} / {3}", "Company cash {0} → {1} · Staffing at payment {2} / {3}", format(receipt.before), format(receipt.after), receipt.workers, receipt.capacity)}</small>
        {expanded && (receipt.observedSamples === 0 ? <small>{t("等待下一次经营采样（每 4,096 模拟帧）", "Waiting for the next business sample (every 4,096 simulation frames)")}</small> : <div className="csm-relief-observation">
            <strong>{t("品牌经营同期观察", "Business performance after funding")}</strong>
            {receipt.turnaround && <small>{t("本次拨款后的采样曾录得品牌利润转正。", "A sample after funding showed a return to profitability.")}</small>}
            <small>{t("营业点 {0} → {1} · 在岗 {2} → {3} · 利润 {4} → {5}", "Locations {0} → {1} · Staff {2} → {3} · Profit {4} → {5}", receipt.baseline.locations, receipt.current.locations, receipt.baseline.workers, receipt.current.workers, profit(receipt.baseline.profit), profit(receipt.current.profit))}</small>
            <small>{receipt.operating ? t("受助营业点仍在经营 · 当前现金 {0}", "Recipient still operating · Current cash {0}", profit(receipt.currentCash)) : t("受助营业点已停业或迁离", "Recipient closed or relocated")}</small>
            <small>{t("以上为拨付后第 {0} 次采样的同期经营变化，受原版客流、用工、税率及市场供需共同影响。", "Comparison at sample {0} after funding. Customer traffic, staffing, taxes, and supply and demand all affect these figures.", receipt.observedSamples)}</small>
        </div>)}
    </section>;
}
