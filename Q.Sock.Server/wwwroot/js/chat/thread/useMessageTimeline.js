import { api } from "../chat-api.js";

const endThreshold = 70;
const pageThreshold = 160;
const maxTimelineItems = 240;

export function useMessageTimeline(props, error, onRead, onResize) {
    const pane = Vue.ref(null);
    const body = Vue.ref(null);
    const list = Vue.ref(null);
    const messages = Vue.shallowRef([]);
    const loading = Vue.ref(false);
    const olderCursor = Vue.ref(null);
    const newerCursor = Vue.ref(null);
    const hasOlder = Vue.computed(() => !!olderCursor.value);
    const hasNewer = Vue.computed(() => !!newerCursor.value);
    const unreadId = Vue.ref(null);
    const highlightId = Vue.ref(null);

    let pageRequest, refreshRequest;
    let followEnd = true;
    let lastTop = 0;
    let reading, refreshAgain = false;

    function bottomDistance() {
        const node = pane.value;
        return node ? node.scrollHeight - node.clientHeight - node.scrollTop : 0;
    }

    function scrollEnd() {
        if (!pane.value || hasNewer.value) return;
        followEnd = true;
        pane.value.scrollTop = pane.value.scrollHeight;
        lastTop = pane.value.scrollTop;
    }

    function visibleIndex() {
        const rows = list.value?.children;
        if (!pane.value || !rows?.length) return 0;
        const top = pane.value.getBoundingClientRect().top;
        let low = 0, high = rows.length - 1;
        while (low < high) {
            const middle = Math.floor((low + high) / 2);
            if (rows[middle].getBoundingClientRect().bottom > top) high = middle;
            else low = middle + 1;
        }
        return low;
    }

    function viewAnchor(removed = null) {
        const rows = list.value?.children;
        if (!rows?.length) return;
        let index = visibleIndex();
        while (index < rows.length - 1 && removed?.has(rows[index].dataset.timelineId)) index++;
        const row = rows[index];
        return { row, top: row.getBoundingClientRect().top };
    }

    async function update(items, stick = followEnd, removed = null) {
        const anchor = stick ? null : viewAnchor(removed);
        messages.value = items;
        await Vue.nextTick();
        if (!pane.value) return;
        if (stick && !hasNewer.value) scrollEnd();
        else if (anchor?.row.isConnected) pane.value.scrollTop += anchor.row.getBoundingClientRect().top - anchor.top;
        lastTop = pane.value.scrollTop;
    }

    function patch(ids, values) {
        const selected = new Set(ids);
        messages.value = messages.value.map(message => selected.has(message.id) ? { ...message, ...values } : message);
    }

    function markRead() {
        if (hasNewer.value || loading.value || !props.focused || document.visibilityState !== "visible" ||
            bottomDistance() >= endThreshold) return;
        const latest = messages.value.findLast(message => message.senderId !== props.me.id);
        if (!latest || latest.id === reading) return;
        reading = latest.id;
        void api("chats/" + props.chat.id + "/read", { method: "POST" }).then(onRead).catch(() => {
            if (reading === latest.id) reading = null;
        });
    }

    function onScroll() {
        const node = pane.value;
        if (!node?.clientHeight) return;
        const previous = lastTop;
        lastTop = node.scrollTop;
        if (hasNewer.value || Math.abs(node.scrollTop - previous) > 1 || bottomDistance() < endThreshold)
            followEnd = !hasNewer.value && bottomDistance() < endThreshold;
        if (!loading.value && node.scrollTop < previous - 1 && node.scrollTop < pageThreshold && hasOlder.value)
            void load({ older: true });
        else if (!loading.value && node.scrollTop > previous + 1 && bottomDistance() < pageThreshold && hasNewer.value)
            void load({ newer: true });
        markRead();
    }

    Vue.watch(() => [pane.value, body.value], ([node, content], _, cleanup) => {
        if (!node || !content) return;
        const observer = new ResizeObserver(() => {
            if (node.clientHeight && followEnd) scrollEnd();
            onResize();
        });
        observer.observe(node);
        observer.observe(content);
        cleanup(() => observer.disconnect());
    }, { flush: "post" });

    function showMessage(id) {
        const row = list.value?.querySelector('[data-timeline-id="' + CSS.escape(id) + '"]');
        if (!row || !pane.value) return;
        followEnd = false;
        highlightId.value = id;
        const host = pane.value.getBoundingClientRect();
        const bounds = row.getBoundingClientRect();
        pane.value.scrollTop += bounds.top - host.top - (pane.value.clientHeight - bounds.height) / 2;
        lastTop = pane.value.scrollTop;
    }

    const unique = items => {
        const seen = new Set();
        return items.filter(item => !seen.has(item.id) && seen.add(item.id));
    };
    function fitWindow(items, keepOlder) {
        if (items.length <= maxTimelineItems) return items;
        const kept = keepOlder ? items.slice(0, maxTimelineItems) : items.slice(-maxTimelineItems);
        const visibleId = list.value?.children[visibleIndex()]?.dataset.timelineId;
        if (!followEnd && visibleId && !kept.some(message => message.id === visibleId)) return items;
        if (keepOlder) newerCursor.value = kept.at(-1).id;
        else olderCursor.value = kept[0].id;
        return kept;
    }
    const historyUrl = () => "chats/" + props.chat.id + "/messages/page";

    async function load({ older = false, newer = false, around = null, initial = false, latest = false } = {}) {
        if (!older && !newer && !around && !initial && !latest) return refreshVisible();
        if (around && messages.value.some(message => message.id === around)) {
            showMessage(around);
            return;
        }
        const cursor = older ? olderCursor.value : newer ? newerCursor.value : around;
        if ((older || newer) && (loading.value || !cursor)) return;
        const query = older ? "?before=" + cursor : newer ? "?after=" + cursor : around ? "?around=" + cursor : "";

        pageRequest?.abort();
        refreshRequest?.abort();
        const controller = new AbortController();
        pageRequest = controller;
        loading.value = true;
        try {
            const page = await api(historyUrl() + query, { signal: controller.signal });
            if (controller.signal.aborted) return;
            if (older || newer) {
                if (older) olderCursor.value = page.previous;
                else newerCursor.value = page.next;
                const combined = unique(older ? [...page.items, ...messages.value] : [...messages.value, ...page.items]);
                await update(fitWindow(combined, older), false);
            } else {
                olderCursor.value = page.previous;
                newerCursor.value = page.next;
                followEnd = !around;
                if (initial && props.chat.unreadCount) {
                    const incoming = page.items.filter(message => message.senderId !== props.me.id);
                    unreadId.value = incoming.at(-Math.min(incoming.length, props.chat.unreadCount))?.id ?? null;
                }
                await update(page.items, !around);
                if (around) showMessage(around);
            }
        } catch (failure) {
            if (!controller.signal.aborted) error.value = failure.message;
        } finally {
            if (pageRequest === controller) {
                loading.value = false;
                markRead();
                if (refreshAgain) {
                    refreshAgain = false;
                    void refreshVisible();
                }
            }
        }
    }

    async function refreshVisible(changedIds = null) {
        if (loading.value || refreshRequest) { refreshAgain = true; return; }
        const controller = new AbortController();
        refreshRequest = controller;
        const start = visibleIndex();
        const visible = messages.value.slice(Math.max(start - 3, 0), start + 35);
        const ids = changedIds || unique([...visible, ...messages.value.slice(-15)]).map(message => message.id);
        const last = hasNewer.value ? null : messages.value.at(-1)?.id;
        try {
            const [snapshot, tail] = await Promise.all([
                ids.length ? api("chats/" + props.chat.id + "/messages/snapshot", {
                    method: "POST", data: { messageIds: ids }, signal: controller.signal
                }) : [],
                !hasNewer.value ? api(historyUrl() + (last ? "?after=" + last : ""), { signal: controller.signal }) : null
            ]);
            if (controller.signal.aborted) return;
            const requested = new Set(ids);
            const current = new Map(snapshot.map(message => [message.id, message]));
            const removed = new Set(ids.filter(id => !current.has(id)));
            if (tail?.next) newerCursor.value = tail.next;
            if (tail && !last) olderCursor.value = tail.previous;
            const combined = unique([
                ...messages.value.flatMap(message => requested.has(message.id) ? current.get(message.id) || [] : message),
                ...(tail?.items || [])
            ]);
            await update(fitWindow(combined, !followEnd), followEnd && !hasNewer.value, removed);
            markRead();
        } catch (failure) {
            if (!controller.signal.aborted) error.value = failure.message;
        } finally {
            if (refreshRequest === controller) refreshRequest = null;
            if (!controller.signal.aborted && refreshAgain) {
                refreshAgain = false;
                void refreshVisible();
            }
        }
    }

    function append(message) {
        if (loading.value) { refreshAgain = true; return; }
        if (!hasNewer.value && !messages.value.some(item => item.id === message.id)) {
            const appended = fitWindow([...messages.value, message], !followEnd);
            void update(appended, followEnd && !hasNewer.value).then(markRead);
        }
    }

    function remove(ids) {
        const removed = new Set(ids);
        const items = messages.value.filter(message => !removed.has(message.id)).map(message =>
            removed.has(message.replyTo?.id) ? { ...message, replyTo: { ...message.replyTo, senderName: null, preview: null } } : message);
        void update(items, followEnd, removed);
    }

    function reset() {
        pageRequest?.abort();
        refreshRequest?.abort();
        refreshRequest = null;
        refreshAgain = false;
        messages.value = [];
        olderCursor.value = newerCursor.value = unreadId.value = highlightId.value = reading = null;
        followEnd = true;
    }
    Vue.onUnmounted(reset);

    return { pane, body, list, messages, load, append, remove, reset, patch, markRead, onScroll,
        scrollEnd, refreshVisible, loading, hasOlder, hasNewer, unreadId, highlightId };
}
