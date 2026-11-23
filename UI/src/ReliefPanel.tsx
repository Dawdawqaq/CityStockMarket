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
    const [open, setOpen] = useState(false);
    const offer = useJsonValue(offerBinding);
    useEffect(() => {
        trigger(group, "selectRelief", listingId, open);
    }, [listingId, open]);
    useEffect(() => () => { trigger(group, "selectRelief", "", false); }, []);

    const currentOffer = offer.id === listingId ? offer : undefined;
    return <div className="csm-relief-panel">
        <button className="csm-relief-toggle" type="button" aria-expanded={open} onClick={() => setOpen(value => !value)}>定向投资<i aria-hidden="true" /></button>
        {currentOffer?.receipt && <PaymentReceipt receipt={currentOffer.receipt} expanded={open} format={format} />}
        {open && <ReliefTicket listingId={listingId} offer={currentOffer?.open ? currentOffer : undefined} format={format} />}
    </div>;
}

function ReliefTicket({ listingId, offer, format }: { listingId: string; offer?: ReliefOffer; format: (amount: number) => string }) {
    const receipt = useValue(receiptBinding);
    const [amount, setAmount] = useState("");
    const [pending, setPending] = useState(0);
    const [message, setMessage] = useState("");
    const pendingRef = useRef(0);

    useEffect(() => {
        if (!pending) return;
        const prefix = `${pending}|`;
        if (receipt.startsWith(prefix)) {
            pendingRef.current = 0;
            setPending(0);
            const status = receipt.slice(prefix.length);
            // 成功拨款统一由到账回执展示，状态区保留失败原因和当前冷却信息。
            setMessage(status.startsWith("已向 ") ? "" : status);
            return;
        }
        const timeout = window.setTimeout(() => {
            pendingRef.current = 0;
            setPending(0);
            setMessage("未收到回执，请先核对资金余额与营业点。");
        }, 6000);
        return () => window.clearTimeout(timeout);
    }, [pending, receipt]);

    const value = Number(amount);
    const valid = /^\d+$/.test(amount) && Number.isSafeInteger(value) && value > 0;
    const canPay = (limit: number) => offer && !offer.reason && !pending && valid && value <= limit;
    const jobFormula = offer ? `${offer.effectiveJobs} 岗位 × ${format(offer.perSeat)}` : "";
    const amountProblem = !offer || amount.length === 0 ? "" : !valid ? "请输入大于 0 的整元金额。"
        : value > offer.branchLimit && offer.branchLimit < offer.globalCap ? `超过该营业点当次额度 ${format(offer.branchLimit)}（${jobFormula}）。`
        : value > offer.globalCap ? `超过全局单笔上限 ${format(offer.globalCap)}。`
        : value > offer.companyRoom ? `超过企业现金可到账空间 ${format(offer.companyRoom)}。` : "";

    function pay(fromTreasury: boolean) {
        if (!offer || pendingRef.current || !canPay(fromTreasury ? offer.treasury : offer.investment)) return;
        const request = ++sequence;
        pendingRef.current = request;
        setPending(request);
        setMessage("");
        trigger(group, "payRelief", listingId, value, fromTreasury, request);
    }

    return <section className="csm-relief-ticket" aria-label="品牌定向投资">
        {offer && <div className="csm-relief-meta"><small>{`冷却名额\u00a0${offer.used}\u00a0/\u00a0${offer.slots}`}</small>
            <small>{`拨付后冷却\u00a0${offer.cooldownHours}\u00a0游戏小时`}</small></div>}
        {offer && !offer.reason && <>
            <div className="csm-relief-target" title={offer.target}>{`受助营业点：${offer.target || "有有效亏损样本的本地营业点"}`}</div>
            <small>{`当次额度 ${format(offer.branchLimit)} · ${jobFormula}${offer.effectiveJobs * offer.perSeat > offer.globalCap ? "（受全局上限限制）" : ""}`}</small>
            <label>拟拨付金额（整元）<input type="text" inputMode="numeric" maxLength={Math.max(6, String(offer.globalCap).length)} value={amount} disabled={pending !== 0}
                onChange={event => { setAmount(event.target.value); setMessage(""); }} /></label>
            {amountProblem && <small className="csm-relief-feedback" role="status">{amountProblem}</small>}
            <div className="csm-relief-sources">
                <div><button type="button" disabled={!canPay(offer.treasury)} onClick={() => pay(true)}>从市财政拨付</button>
                    <small>{`最多\u00a0${format(offer.treasury)}`}</small>
                    {!amountProblem && valid && value > offer.treasuryBalance && <small className="csm-relief-feedback">市财政余额不足。</small>}</div>
                <div><button type="button" disabled={!canPay(offer.investment)} onClick={() => pay(false)}>从投资账户拨付</button>
                    <small>{`最多\u00a0${format(offer.investment)}`}</small>
                    {!amountProblem && valid && value > offer.investmentBalance && <small className="csm-relief-feedback">投资账户可划回余额不足。</small>}</div>
            </div>
        </>}
        <div className="csm-relief-status" role="status">
            {pending ? "正在确认拨款…" : message || (offer ? offer.reason : "正在核对营业点…")}
        </div>
    </section>;
}

function PaymentReceipt({ receipt, expanded, format }: { receipt: ReliefReceipt; expanded: boolean; format: (amount: number) => string }) {
    const month = receipt.month ? `${Math.floor(receipt.month / 1024)} 年 ${receipt.month % 1024} 月` : "本次会话";
    const profit = (value?: number) => typeof value === "number" ? format(value) : "缺样本";
    return <section className="csm-relief-receipt" aria-label="最近拨款回执">
        <div><strong>{`已到账\u00a0${format(receipt.amount)}`}</strong><small>{`${month} · ${receipt.source} → ${receipt.target || "本地营业点"}`}</small></div>
        <small>{`企业现金 ${format(receipt.before)} → ${format(receipt.after)} · 拨付时在岗\u00a0${receipt.workers}\u00a0/\u00a0${receipt.capacity}`}</small>
        {expanded && (receipt.observedSamples === 0 ? <small>等待下一次经营采样（每 4,096 模拟帧）</small> : <div className="csm-relief-observation">
            <strong>品牌经营同期观察</strong>
            {receipt.turnaround && <small>本次拨款后的采样曾录得品牌利润转正。</small>}
            <small>{`营业点 ${receipt.baseline.locations} → ${receipt.current.locations} · 在岗 ${receipt.baseline.workers} → ${receipt.current.workers} · 利润 ${profit(receipt.baseline.profit)} → ${profit(receipt.current.profit)}`}</small>
            <small>{receipt.operating ? `受助营业点仍在经营 · 当前现金 ${profit(receipt.currentCash)}` : "受助营业点已停业或迁离"}</small>
            <small>{`以上为拨付后第 ${receipt.observedSamples} 次采样的同期经营变化，受原版客流、用工、税率及市场供需共同影响。`}</small>
        </div>)}
    </section>;
}
