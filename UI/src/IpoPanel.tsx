import React, { useEffect, useRef, useState } from "react";
import { bindValue, trigger, useValue } from "cs2/api";
import { Tooltip } from "cs2/ui";
import { useMarketText } from "./i18n";
import { bindJsonValue, useJsonValue } from "./jsonBinding";
import { labelMonth } from "./GrowthChart";
import { compareSortValues, SortHeader, SortDirection } from "./SortHeader";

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
    candidateMonth: number;
    candidateOrder: number;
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
    const [search, setSearch] = useState("");
    const [readyOnly, setReadyOnly] = useState(false);
    const [sort, setSort] = useState<{ field: "arrival" | "price"; direction: SortDirection } | null>(null);
    const [draft, setDraft] = useState<{ value: string; suggestion: number } | null>(null);
    const [feedback, setFeedback] = useState("");
    const [aliases, setAliases] = useState<ReadonlyMap<string, string>>(() => new Map());
    const [editingName, setEditingName] = useState(false);
    const [pending, setPending] = useState(0);
    const inFlight = useRef(0);
    const ready = (row: Candidate) => queue.openSlots > 0 && !row.sectorFull && (!manual || row.suggested > 0);
    const query = search.trim().toLowerCase();
    const candidateName = (row: Candidate) => aliases.get(row.id)?.trim() || row.name;
    const rows = queue.rows.filter(row => (!readyOnly || ready(row)) && `${candidateName(row)} ${row.name}`.toLowerCase().includes(query))
        .sort((a, b) => {
            if (!sort) return Number(ready(b)) - Number(ready(a)) || b.workers - a.workers || a.name.localeCompare(b.name);
            const value = (row: Candidate) => (sort.field === "price" ? row.suggested : row.candidateOrder) || null;
            return compareSortValues(value(a), value(b), sort.direction) || a.name.localeCompare(b.name);
        });
    const candidate = rows.find(row => row.id === selectedId) ?? rows[0];

    function changeSort(field: "arrival" | "price") {
        setSort(current => ({ field, direction: current?.field === field && current.direction === "descending" ? "ascending" : "descending" }));
    }

    function candidateStatus(row: Candidate) {
        if (ready(row)) return manual ? t("可审批", "Ready for approval") : t("可自动挂牌", "Ready for automatic listing");
        if (queue.openSlots === 0) return t("等席位", "Waiting for seat");
        if (row.sectorFull) return t("板块满额", "Sector full");
        return t("等利润样本", "Waiting for profit sample");
    }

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
        : !manual ? ""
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

    return <div className="csm-body csm-ipo">
        <aside className="csm-list">
            <div className="csm-ipo-queue-header csm-surface">
                <strong>{manual ? t("待审批品牌", "IPO candidates") : t("自动上市 · 系统定价", "Automatic listing · System pricing")}</strong>
                <span>{t("可用席位 {0} · 候选 {1}", "Open seats {0} · Candidates {1}", queue.openSlots, queue.rows.length)}</span>
            </div>
            <div className="csm-management-search">
                <input className="csm-input" type="text" value={search} disabled={Boolean(pending)} onChange={event => setSearch(event.target.value)}
                    aria-label={t("搜索候选企业", "Search IPO candidates")} placeholder={t("搜索候选企业…", "Search candidates…")} />
            </div>
            <div className="csm-management-filters">
                <button className="csm-button csm-chip" type="button" aria-pressed={sort === null} disabled={Boolean(pending)} onClick={() => setSort(null)}
                    title={t("优先显示当前可上市的企业，再按在岗人数排序。", "Shows candidates ready to list first, then ranks by staffing.")}>{t("推荐排序", "Recommended")}</button>
                <button className="csm-button csm-chip" type="button" aria-pressed={readyOnly} disabled={Boolean(pending)} onClick={() => setReadyOnly(value => !value)}>
                    {manual ? t("仅可审批", "Ready for approval") : t("仅可挂牌", "Ready to list")}
                </button>
            </div>
            <div className="csm-row csm-labels csm-management-list-row csm-table-head">
                <span className="csm-brand">{t("品牌", "Brand")}</span>
                <SortHeader className="csm-ipo-arrival csm-number" label={t("进入候选", "Queue date")}
                    direction={sort?.field === "arrival" ? sort.direction : undefined} onClick={() => changeSort("arrival")} />
                <SortHeader className="csm-ipo-price-column csm-number" label={t("建议价", "Suggested")}
                    direction={sort?.field === "price" ? sort.direction : undefined} onClick={() => changeSort("price")} />
            </div>
            <div className="csm-list-scroll">
                {rows.map(row => <button className="csm-row csm-stock csm-management-list-row csm-table-row" type="button" key={row.id}
                    aria-pressed={row.id === candidate?.id} disabled={Boolean(pending)} onClick={() => { setSelectedId(row.id); setDraft(null); setFeedback(""); }}>
                    <span className="csm-brand">
                        <i className="csm-dot" style={{ backgroundColor: sectors[row.sector]?.color }} />
                        <span className="csm-ipo-candidate-name">
                            <span className="csm-brand-title" title={candidateName(row)}>{candidateName(row)}</span>
                            <small className="csm-badge" data-ready={ready(row)}>{candidateStatus(row)}</small>
                        </span>
                    </span>
                    <span className="csm-ipo-arrival csm-number">{row.candidateMonth ? labelMonth(t, row.candidateMonth) : "—"}</span>
                    <span className="csm-ipo-price-column csm-number">{row.suggested ? formatPrice(row.suggested) : "—"}</span>
                </button>)}
                {!rows.length && <div className="csm-ipo-empty">{queue.rows.length
                    ? t("当前筛选下没有候选企业。", "No candidates match the current filters.") : queue.sampled
                    ? t("暂无达到上市门槛的本地品牌。", "No local brands meet the IPO criteria.")
                    : t("等待第一轮经营采样。", "Waiting for the first business sample.")}</div>}
            </div>
        </aside>
        <section className="csm-treasury csm-ipo-detail">
            {candidate && <>
                <div className="csm-ipo-heading">
                    <h2 title={alias.trim() || candidate.name}>{alias.trim() || candidate.name}</h2>
                    <div className="csm-company-actions">
                        <button className="csm-button csm-ghost" type="button" disabled={!manual || Boolean(pending)} onClick={() => setEditingName(current => !current)}>{t("修改名称", "Change name")}</button>
                        <button className="csm-button csm-ghost" type="button" disabled={Boolean(locatingId)} onClick={() => locate(candidate.id, alias.trim() || candidate.name)}>{t("地图定位", "Locate on map")}</button>
                    </div>
                </div>
                {alias.trim() && <div className="csm-treasury-note">{candidate.name}</div>}
                {editingName && <label className="csm-alias-form">
                    <input className="csm-input" type="text" aria-label={t("上市名称", "Listing name")} placeholder={candidate.name}
                        maxLength={aliasLimit} disabled={Boolean(pending)} value={alias} onChange={event => {
                            const value = event.target.value;
                            setAliases(current => new Map(current).set(candidate.id, value));
                        }} />
                    <small>{t("批准时保存为股市名称，留空使用游戏名称。", "Saved as the market name on approval. Leave blank to use the game name.")}</small>
                </label>}
                {focusError === candidate.id && <div className="csm-status csm-feedback-warn">{t("暂无可定位的营业点。", "No locations available to focus.")}</div>}
                <div className="csm-treasury-note">{[sectors[candidate.sector]?.name, candidate.product && getProductName(candidate.product)].filter(Boolean).join(" · ")}</div>
                <div className="csm-ipo-candidate-context">
                    <strong className="csm-badge" data-ready={ready(candidate)}>{candidateStatus(candidate)}</strong>
                    {candidate.candidateMonth > 0 && <small title={t("记录本次进城后首次达到上市门槛的采样时间。", "The first eligible sample since loading this city.")}>
                        {t("本次进城进入候选 · {0}", "Entered queue this session · {0}", labelMonth(t, candidate.candidateMonth))}
                    </small>}
                </div>
                <div className="csm-treasury-balances csm-stat-group">
                    <div className="csm-treasury-metric"><span>{t("营业点", "Locations")}</span><strong>{candidate.locations}</strong></div>
                    <div className="csm-treasury-metric"><span>{t("在岗／岗位", "Staff / jobs")}</span><strong>{`${candidate.workers.toLocaleString()} / ${candidate.capacity.toLocaleString()}`}</strong></div>
                    <div className="csm-treasury-metric"><span>{t("利润率", "Profit margin")}</span><strong>{candidate.margin == null ? "—" : `${(candidate.margin * 100).toFixed(1)}%`}</strong></div>
                    <div className="csm-treasury-metric"><span>{t("建议发行价", "Suggested issue price")}</span><strong>{suggested ? formatPrice(suggested) : "—"}</strong></div>
                </div>
                {manual && <div className="csm-ipo-order csm-surface">
                    <div className="csm-ipo-price">
                        <label className="csm-treasury-field">{t("发行价", "Issue price")}
                            <input className="csm-input" value={input} type="text" inputMode="decimal" maxLength={7} disabled={Boolean(pending) || !suggested}
                                onChange={event => setDraft({ value: event.target.value, suggestion: suggested })} />
                        </label>
                        {suggested > 0 && <Tooltip tooltip={t("建议价基于营业点、用工、利润率和税率。发行价可在建议价上下 10% 内调整，并受全市股价上下限约束。", "The suggestion uses locations, staffing, profit margin and tax. The issue price may vary by 10% either way, within exchange price limits.")}>
                            <div className="csm-treasury-note">{t("允许区间 {0} 至 {1}", "Allowed range {0} to {1}", formatPrice(candidate.minimum), formatPrice(candidate.maximum))}</div>
                        </Tooltip>}
                    </div>
                    <div className="csm-treasury-actions">
                        <div><button className="csm-button csm-ghost csm-ghost-outlined" type="button" disabled={Boolean(pending) || !suggested || !draft} onClick={() => setDraft(null)}>{t("采用建议价", "Use suggested price")}</button></div>
                        <div><button className="csm-submit csm-button csm-button--primary" data-action="approve" type="button" disabled={!queue.manual || Boolean(pending) || Boolean(block)} onClick={approve}>
                            {pending ? t("等待回执", "Waiting for receipt") : t("批准上市", "Approve listing")}
                        </button></div>
                    </div>
                </div>}
                {(!manual || block) && <div className={`csm-status${block ? " csm-feedback-warn" : ""}`}>{block || t("下一轮采样按现行门槛与配额自动挂牌。", "Eligible brands are admitted automatically after the next sample, subject to seat quotas.")}</div>}
            </>}
            {feedback && <div className="csm-status csm-feedback-ok" role="status">{feedback}</div>}
        </section>
    </div>;
}
