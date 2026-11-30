import React, { useEffect, useRef, useState } from "react";
import { bindValue, trigger, useValue } from "cs2/api";
import { Tooltip } from "cs2/ui";
import { useMarketText } from "./i18n";
import { bindJsonValue, useJsonValue } from "./jsonBinding";

interface Candidate {
    id: string;
    name: string;
    sector: number;
    product: string;
    workers: number;
    locations: number;
    capacity: number;
    margin?: number;
    suggested: number;
    minimum: number;
    maximum: number;
    sectorFull: boolean;
}

interface Queue {
    manual: boolean;
    sampled: boolean;
    openSlots: number;
    rows: Candidate[];
}

const group = "cityStockMarket";
const queueBinding = bindJsonValue<Queue>(group, "ipoQueue", { manual: false, sampled: false, openSlots: 0, rows: [] });
const receiptBinding = bindValue(group, "ipoStatus", "");
let requestSequence = 0;

interface Props {
    manual: boolean;
    sectors: readonly { name: string; color: string }[];
    formatPrice: (cents: number) => string;
    getProductName: (key: string) => string;
    aliasLimit: number;
    locate: (id: string, name: string) => void;
    locatingId?: string;
    focusError: string;
}

function priceInCents(value: string): number {
    const parts = /^(\d{1,4})(?:[.,](\d{1,2}))?$/.exec(value.trim());
    return parts ? Number(parts[1]) * 100 + Number((parts[2] ?? "").padEnd(2, "0")) : 0;
}

export function IpoPanel({ manual, sectors, formatPrice, getProductName, aliasLimit, locate, locatingId, focusError }: Props) {
    const t = useMarketText();
    const queue = useJsonValue(queueBinding);
    const receipt = useValue(receiptBinding);
    const [selectedId, setSelectedId] = useState("");
    const [draft, setDraft] = useState<{ value: string; suggestion: number } | null>(null);
    const [feedback, setFeedback] = useState("");
    const [aliases, setAliases] = useState<ReadonlyMap<string, string>>(() => new Map());
    const [editingName, setEditingName] = useState(false);
    const [pending, setPending] = useState(0);
    const inFlight = useRef(0);
    const candidate = queue.rows.find(row => row.id === selectedId) ?? queue.rows[0];

    useEffect(() => {
        setDraft(null);
        setEditingName(false);
    }, [candidate?.id]);
    useEffect(() => {
        if (!pending) return;
        const prefix = `${pending}|`;
        if (receipt.startsWith(prefix)) {
            setFeedback(receipt.slice(prefix.length));
            inFlight.current = 0;
            setPending(0);
            return;
        }
        const timer = window.setTimeout(() => {
            setFeedback(t("未收到审批回执，请先核对上市名单。", "No approval receipt. Check the listings before trying again."));
            inFlight.current = 0;
            setPending(0);
        }, 6000);
        return () => window.clearTimeout(timer);
    }, [pending, receipt, t]);

    const alias = candidate ? aliases.get(candidate.id) ?? "" : "";
    const suggested = candidate?.suggested ?? 0;
    const input = draft?.value ?? (suggested > 0 ? (suggested / 100).toFixed(2) : "");
    const price = priceInCents(input);
    const block = !candidate ? "" : !queue.openSlots
        ? t("交易所已无可用席位。", "No open exchange seats.")
        : candidate.sectorFull ? t("细分均衡下该板块的配额已满。可等席位释放，或在「交易所 → 新股选取模式」切到规模优先，等下一轮采样生效。", "This sector is full under Balanced. Wait for a seat, or switch Listing selection to Workforce first and wait for the next sample.")
        : !suggested ? t("等待有效利润样本。", "Waiting for a valid profit sample.")
        : draft && draft.suggestion !== suggested ? t("建议价已更新，请重新输入或采用建议价。", "The suggested price changed. Re-enter the price or use the new suggestion.")
        : price < candidate.minimum || price > candidate.maximum ? t("请输入区间内的发行价，最多两位小数。", "Enter a price within the range, with up to two decimals.") : "";

    function approve() {
        if (!candidate || !queue.manual || block || inFlight.current) return;
        const request = ++requestSequence;
        inFlight.current = request;
        setPending(request);
        setFeedback("");
        trigger(group, "approveIpo", candidate.id, suggested, price, `${request}|${alias}`);
    }

    if (!manual) return <section className="csm-treasury" aria-label={t("IPO 审批", "IPO approvals")}>
        <h2>{t("自动上市 · 系统定价", "Automatic listing · System pricing")}</h2>
        <p className="csm-treasury-note">{t("要逐家审批，请在「选项 → 城市股市 → 交易所」选择手动审批，设置将在下一轮经营采样后生效。", "To approve listings individually, select Manual approval under Options → City Stock Market → Exchange. It takes effect after the next business sample.")}</p>
    </section>;

    return <div className="csm-body csm-ipo">
        <aside className="csm-list">
            <div className="csm-ipo-queue-header">
                <strong>{t("待审批品牌", "IPO candidates")}</strong>
                <span>{t("可用席位 {0} · 待审批 {1}", "Open seats {0} · Candidates {1}", queue.openSlots, queue.rows.length)}</span>
            </div>
            <div className="csm-row csm-labels csm-ipo-row">
                <span>{t("品牌", "Brand")}</span>
                <span>{t("建议发行价", "Suggested price")}</span>
            </div>
            <div className="csm-list-scroll">
                {queue.rows.map(row => <button className="csm-row csm-stock csm-ipo-row" type="button" key={row.id}
                    aria-pressed={row.id === candidate?.id} disabled={Boolean(pending)} onClick={() => { setSelectedId(row.id); setDraft(null); setFeedback(""); }}>
                    <span className="csm-brand"><i className="csm-dot" style={{ backgroundColor: sectors[row.sector]?.color }} /><span className="csm-brand-title" title={aliases.get(row.id)?.trim() || row.name}>{aliases.get(row.id)?.trim() || row.name}</span></span>
                    <span>{row.suggested ? formatPrice(row.suggested) : "—"}</span>
                </button>)}
                {!queue.rows.length && <div className="csm-ipo-empty">{queue.sampled
                    ? t("暂无达到上市门槛的本地品牌。", "No local brands meet the IPO criteria.")
                    : t("等待第一轮经营采样。", "Waiting for the first business sample.")}</div>}
            </div>
        </aside>
        <section className="csm-treasury csm-ipo-detail">
            {candidate && <>
                <div className="csm-ipo-heading">
                    <h2 title={alias.trim() || candidate.name}>{alias.trim() || candidate.name}</h2>
                    <div className="csm-company-actions">
                        <button type="button" disabled={Boolean(pending)} onClick={() => setEditingName(current => !current)}>{t("修改名称", "Change name")}</button>
                        <button type="button" disabled={Boolean(locatingId)} onClick={() => locate(candidate.id, alias.trim() || candidate.name)}>{t("地图定位", "Locate on map")}</button>
                    </div>
                </div>
                {alias.trim() && <div className="csm-treasury-note">{candidate.name}</div>}
                {editingName && <label className="csm-alias-form">
                    <input type="text" aria-label={t("上市名称", "Listing name")} placeholder={candidate.name}
                        maxLength={aliasLimit} disabled={Boolean(pending)} value={alias} onChange={event => {
                            const value = event.target.value;
                            setAliases(current => new Map(current).set(candidate.id, value));
                        }} />
                    <small>{t("批准时保存为股市名称，留空使用游戏名称。", "Saved as the market name on approval. Leave blank to use the game name.")}</small>
                </label>}
                {focusError === candidate.id && <div className="csm-status">{t("暂无可定位的营业点。", "No locations available to focus.")}</div>}
                <div className="csm-treasury-note">{[sectors[candidate.sector]?.name, candidate.product && getProductName(candidate.product)].filter(Boolean).join(" · ")}</div>
                <div className="csm-treasury-balances">
                    <div className="csm-treasury-metric"><span>{t("营业点", "Locations")}</span><strong>{candidate.locations}</strong></div>
                    <div className="csm-treasury-metric"><span>{t("在岗／岗位", "Staff / jobs")}</span><strong>{`${candidate.workers.toLocaleString()} / ${candidate.capacity.toLocaleString()}`}</strong></div>
                    <div className="csm-treasury-metric"><span>{t("利润率", "Profit margin")}</span><strong>{candidate.margin == null ? "—" : `${(candidate.margin * 100).toFixed(1)}%`}</strong></div>
                    <div className="csm-treasury-metric"><span>{t("建议发行价", "Suggested issue price")}</span><strong>{suggested ? formatPrice(suggested) : "—"}</strong></div>
                </div>
                <div className="csm-ipo-order">
                    <div className="csm-ipo-price">
                        <label className="csm-treasury-field">{t("发行价", "Issue price")}
                            <input value={input} type="text" inputMode="decimal" maxLength={7} disabled={Boolean(pending) || !suggested}
                                onChange={event => setDraft({ value: event.target.value, suggestion: suggested })} />
                        </label>
                        {suggested > 0 && <Tooltip tooltip={t("建议价基于营业点、用工、利润率和税率。发行价可在建议价上下 10% 内调整，并受全市股价上下限约束。", "The suggestion uses locations, staffing, profit margin and tax. The issue price may vary by 10% either way, within exchange price limits.")}>
                            <div className="csm-treasury-note">{t("允许区间 {0} 至 {1}", "Allowed range {0} to {1}", formatPrice(candidate.minimum), formatPrice(candidate.maximum))}</div>
                        </Tooltip>}
                    </div>
                    <div className="csm-treasury-actions">
                        <div><button className="csm-secondary" type="button" disabled={Boolean(pending) || !suggested || !draft} onClick={() => setDraft(null)}>{t("采用建议价", "Use suggested price")}</button></div>
                        <div><button className="csm-submit" data-action="approve" type="button" disabled={!queue.manual || Boolean(pending) || Boolean(block)} onClick={approve}>
                            {pending ? t("等待回执", "Waiting for receipt") : t("批准上市", "Approve listing")}
                        </button></div>
                    </div>
                </div>
                {block && <div className="csm-status">{block}</div>}
            </>}
            {feedback && <div className="csm-status" role="status">{feedback}</div>}
        </section>
    </div>;
}
