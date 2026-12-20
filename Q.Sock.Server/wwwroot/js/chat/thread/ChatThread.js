import UiOutlet from "../modules/UiOutlet.js";
import { groupMessages } from "./message-groups.js";
import ComposerInput from "./ComposerInput.js";
import { useMessageTimeline } from "./useMessageTimeline.js";
import MessageFormatMenu from "./MessageFormatMenu.js";
import MessageContent from "./MessageContent.js";
import DraftAttachments from "./DraftAttachments.js";
import PhotoViewer from "./PhotoViewer.js";
import { attachmentLimit, uploadDraftAttachment, useDraftAttachments } from "./draft-attachments.js";
import { emojiSuggestions, loadEmojis, openEmojiPrefix } from "../emoji/emojis.js";
import { completeEmoji, emojiHints, handleEmojiPaste } from "../emoji/emoji-input.js";
import { api, dayLabel, operationId, timeLabel } from "../chat-api.js";
import EmojiPicker from "../emoji/EmojiPicker.js";
import IconButton from "../../components/IconButton.js";

const touchPressDelay = 480;
const touchMoveLimit = 12;
const interactiveSelector = "button,a,input,textarea,select,summary,[role=button]";
const isTouch = event => event.pointerType === "touch" || event.pointerType === "pen" || event.sourceCapabilities?.firesTouchEvents;
const recordFormats = ["audio/webm;codecs=opus", "audio/ogg;codecs=opus", "audio/mp4"];

export default {
    components: { UiOutlet, ComposerInput, MessageFormatMenu, MessageContent, EmojiPicker, IconButton, DraftAttachments, PhotoViewer },
    props: { chat: Object, me: Object, focused: Boolean, liveEvent: Object, jumpTo: String, presence: Object, typists: Array },
    emits: ["forward", "updated"],
    setup(props, { emit }) {
        const error = Vue.ref("");
        const { pane, body, list, messages, load, append, remove, reset, patch, markRead, onScroll: scrollTimeline, scrollEnd,
            refreshVisible, loading, hasOlder, hasNewer, unreadId, highlightId } =
            useMessageTimeline(props, error, () => emit("updated"), positionVisibleActions);
        const selectedIds = Vue.reactive(new Map());
        const confirmDelete = Vue.ref(false);
        const deleting = Vue.ref(false);
        const pinning = Vue.ref(false);
        const selectionBusy = Vue.computed(() => deleting.value || pinning.value);
        const selection = Vue.computed(() => {
            if (!selectedIds.size) return [];
            const latest = new Map(messages.value.filter(message => selectedIds.has(message.id))
                .map(message => [message.id, message]));
            return [...selectedIds.values()].map(message => latest.get(message.id) ?? message)
                .sort((a, b) => Date.parse(a.sentAtUtc) - Date.parse(b.sentAtUtc) || a.id.localeCompare(b.id));
        });
        const singleSelection = Vue.computed(() => selection.value.length === 1 ? selection.value[0] : null);
        const allPinned = Vue.computed(() => selection.value.length > 0 && selection.value.every(message => message.pinnedAtUtc));
        const canPin = Vue.computed(() => props.chat.canWrite && (props.chat.type === "direct" || props.chat.canManage || props.me.isAdmin));
        let press = null;
        let lastTouch = null;

        function clearSelection() {
            if (selectionBusy.value) return;
            selectedIds.clear();
            confirmDelete.value = false;
        }
        function select(message) {
            if (selectionBusy.value) return;
            confirmDelete.value = false;
            if (selectedIds.has(message.id)) selectedIds.delete(message.id);
            else if (selectedIds.size < 200) selectedIds.set(message.id, message);
        }

        function cancelMessagePress() {
            if (!press) return;
            clearTimeout(press.timer);
            press = null;
        }
        function startMessagePress(event, message) {
            if (!isTouch(event) || !event.isPrimary || event.button !== 0 ||
                event.target.closest("input,textarea,select,video[controls],audio[controls]"))
                return;
            cancelMessagePress();
            lastTouch = null;
            const pending = { id: message.id, pointer: event.pointerId, x: event.clientX, y: event.clientY, held: false };
            pending.timer = setTimeout(() => {
                if (press !== pending || selectionBusy.value) return;
                pending.held = true;
                lastTouch = { id: pending.id, held: true };
                if (!selectedIds.has(message.id)) select(message);
            }, touchPressDelay);
            press = pending;
        }
        function moveMessagePress(event) {
            if (event.pointerId === press?.pointer && !press.held &&
                Math.hypot(event.clientX - press.x, event.clientY - press.y) > touchMoveLimit)
                cancelMessagePress();
        }
        function releaseMessagePress(event) {
            if (event.pointerId !== press?.pointer) return;
            lastTouch = { id: press.id, held: press.held };
            cancelMessagePress();
        }
        function resetTouchClick() {
            lastTouch = null;
        }
        function suppressLongPressClick(event) {
            if (!lastTouch?.held || !(isTouch(event) || (!event.pointerType && event.detail > 0))) return;
            lastTouch = null;
            event.preventDefault();
            event.stopPropagation();
        }
        function clickMessage(event, message) {
            const touch = isTouch(event) || (!event.pointerType && event.detail > 0 &&
                (lastTouch?.id === message.id || window.matchMedia("(pointer: coarse)").matches));
            lastTouch = null;
            if (touch && selectedIds.size && event.detail > 0) {
                event.preventDefault();
                event.stopPropagation();
                select(message);
                return;
            }
            if (!touch && !event.target.closest(interactiveSelector) && window.getSelection()?.isCollapsed !== false)
                select(message);
        }
        function messageContextMenu(event, message) {
            if (!isTouch(event) && !window.matchMedia("(pointer: coarse)").matches && !selectedIds.size) {
                positionMessageActions(event.currentTarget);
                touchAction.value = touchAction.value === message.id ? null : message.id;
            }
        }

        function positionMessageActions(message) {
            const actions = message?.querySelector(".chat-message-actions");
            const viewport = pane.value;
            const height = actions?.offsetHeight;
            if (!height || !viewport?.clientHeight) return;

            const top = viewport.getBoundingClientRect().top + viewport.clientTop;
            const bottom = top + viewport.clientHeight;
            const row = message.getBoundingClientRect();
            if (row.bottom <= top || row.top >= bottom) {
                actions.style.visibility = "hidden";
                actions.style.translate = "";
                return;
            }

            const preferred = row.top + message.clientTop + actions.offsetTop;
            const visible = Math.max(top, Math.min(preferred, bottom - height));
            const translation = visible === preferred ? "" : `0px ${visible - preferred}px`;
            if (actions.style.visibility) actions.style.visibility = "";
            if (actions.style.translate !== translation) actions.style.translate = translation;
        }

        function positionVisibleActions() {
            const viewport = pane.value;
            if (!viewport) return;
            const hovered = viewport.querySelector(".chat-message:hover");
            const focused = document.activeElement?.closest(".chat-message");
            positionMessageActions(hovered);
            if (focused && focused !== hovered && viewport.contains(focused)) positionMessageActions(focused);
        }

        function onScroll() {
            scrollTimeline();
            positionVisibleActions();
        }

        Vue.watch(() => selectedIds.size, size => {
            if (!size) positionVisibleActions();
        }, { flush: "post" });

        async function copySelection() {
            try { await navigator.clipboard.writeText(selection.value.map(m=>m.text || m.attachments.map(f=>f.name).join(", ")).join("\n")); clearSelection(); }
            catch {error.value="Не удалось скопировать сообщения.";}
        }
        const composer = Vue.ref(null);
        const formatting = Vue.ref(null);
        const draft = Vue.ref("");
        const { queued, sendOriginal, draftPhotoId, draftPhotos, enqueue, removeQueued, clearQueued } = useDraftAttachments();
        const draggingFiles = Vue.ref(false);
        let dragDepth = 0;
        const sending = Vue.ref(false);
        const editing = Vue.ref(null);
        const editText = Vue.ref("");
        const composerText = Vue.computed({
            get: () => editing.value ? editText.value : draft.value,
            set: value => { if (editing.value) editText.value = value; else draft.value = value; }
        });
        const replying = Vue.ref(null);
        const attachOpen = Vue.ref(false);
        const emojiOpen = Vue.ref(false);
        const recording = Vue.ref(false);
        const recordingTime = Vue.ref(0);
        const touchAction = Vue.ref(null);
        const pendingDelete = Vue.ref(null);
        let recorder;
        let stream;
        let recordClock;
        let lastTyping = 0;
        let canceled = false;
        let disposed = false;
        let lastAttempt = null;

        const rows = Vue.computed(() => groupMessages(messages.value, unreadId.value, dayLabel));

        Vue.watch(() => props.chat.id, () => {
            stopRecording(true);
            reset();
            clearQueued();
            stopDraggingFiles();
            cancelMessagePress();
            lastTouch = null;
            selectedIds.clear();
            confirmDelete.value = false;
            editText.value = "";
            replying.value = editing.value = pendingDelete.value = null;
            error.value = draft.value = "";
            lastAttempt = null;
            void load({ initial: true, around: props.jumpTo });
        }, { immediate: true });
        Vue.watch(() => props.jumpTo, value => {
            if (value) void load({ around: value });
        });
        Vue.watch(() => props.focused, markRead);
        Vue.watch(() => props.liveEvent, async event => {
            if (event?.kind === "space-roles" && event.spaceId === props.chat.spaceId) {
                void load();
                return;
            }
            if (event?.chatId !== props.chat.id) return;
            if (event.kind === "message" && event.value?.deletedIds) removeMessages(event.value.deletedIds);
            else if (event.kind === "message" && event.value?.message) append(event.value.message);
            else if (event.kind === "message" && event.value?.pinnedIds) {
                applyPinState(event.value.pinnedIds, event.value.pinnedAtUtc);
                void load();
            }
            else if (event.kind === "message" && event.value?.changedIds) void refreshVisible(event.value.changedIds);
            else if (["message", "read", "members", "permissions", "roles"].includes(event.kind)) void load();
        });
        Vue.onMounted(() => document.addEventListener("visibilitychange", markRead));
        Vue.onUnmounted(() => {
            disposed = true;
            cancelMessagePress();
            stopRecording(true);
            document.removeEventListener("visibilitychange", markRead);
        });

        const canSend = Vue.computed(() => !!composerText.value.trim() || (!editing.value && !!queued.value.length));
        const clockText = Vue.computed(() => Math.floor(recordingTime.value / 60) + ":" + String(recordingTime.value % 60).padStart(2, "0"));
        const editable = message => message.senderId === props.me.id;
        const deletable = message => editable(message) || props.chat.canModerateMessages;
        const canDeleteSelection = Vue.computed(() => selection.value.length > 0 && selection.value.every(deletable));

        async function deleteSelection() {
            if (!canDeleteSelection.value || selectionBusy.value) return;
            if (!confirmDelete.value) {
                confirmDelete.value = true;
                return;
            }
            const messageIds = selection.value.map(message => message.id);
            deleting.value = true;
            error.value = "";
            try {
                await api("chats/" + props.chat.id + "/messages/delete", { method:"POST", data:{ messageIds } });
                removeMessages(messageIds);
                confirmDelete.value = false;
                await load();
                emit("updated");
            } catch (failure) { error.value = failure.message; }
            finally { deleting.value = false; }
        }

        function removeMessages(ids) {
            const removed = new Set(ids);
            remove(ids);
            for (const id of removed) selectedIds.delete(id);
            if (removed.has(replying.value?.id)) replying.value = null;
        }

        function canAttach() {
            return props.chat.canWrite && !sending.value && !recording.value && !editing.value && !selection.value.length;
        }

        function queueFiles(event, kind) {
            if (canAttach()) enqueue(event.target.files ?? [], kind);
            event.target.value = "";
            attachOpen.value = false;
        }

        function paste(event) {
            const clipboard = event.clipboardData;
            if (!clipboard) return;
            const files = clipboard.files.length ? clipboard.files : [...clipboard.items]
                .filter(item => item.kind === "file").map(item => item.getAsFile()).filter(Boolean);
            if (files.length && canAttach()) {
                event.preventDefault();
                enqueue(files);
            } else handleEmojiPaste(event);
        }

        function isFileDrag(event) {
            const transfer = event.dataTransfer;
            return !!(transfer?.types.includes("Files") || transfer?.files.length);
        }

        function stopDraggingFiles() {
            dragDepth = 0;
            draggingFiles.value = false;
        }

        function dragEnter(event) {
            if (!isFileDrag(event) || !canAttach()) return;
            event.preventDefault();
            dragDepth++;
            draggingFiles.value = true;
        }

        function dragLeave() {
            if (dragDepth > 0 && --dragDepth === 0) stopDraggingFiles();
        }

        function dragOver(event) {
            if (!isFileDrag(event)) return;
            event.preventDefault();
            event.dataTransfer.dropEffect = canAttach() ? "copy" : "none";
        }

        function dropFiles(event) {
            stopDraggingFiles();
            if (!isFileDrag(event)) return;
            event.preventDefault();
            if (canAttach()) enqueue(event.dataTransfer.files);
        }

        function removeDraft(id) {
            if (!sending.value) removeQueued([id]);
        }

        void loadEmojis();
        const caret = Vue.ref(0);
        const choice = Vue.ref(0);
        const prefix = Vue.computed(() => openEmojiPrefix(composerText.value, caret.value));
        const suggestions = Vue.computed(() => emojiHints.value && !emojiOpen.value ? emojiSuggestions(prefix.value) : []);
        function updateCaret() { caret.value = composer.value?.selectionStart ?? 0; choice.value = 0; }
        function acceptEmoji(symbol) {
            composer.value.setSelectionRange(caret.value - prefix.value.length, caret.value);
            insertEmoji(symbol);
        }
        function keydown(event) {
            if (event.isComposing || formatting.value?.shortcut(event)) return;
            if (!event.shiftKey && suggestions.value.length && ["ArrowRight","ArrowLeft","Tab","Enter","Escape"].includes(event.key)) {
                event.preventDefault(); event.stopPropagation();
                if (event.key === "Escape") caret.value = 0;
                else if (event.key === "ArrowRight" || event.key === "ArrowLeft")
                    choice.value = (choice.value + suggestions.value.length + (event.key === "ArrowRight" ? 1 : -1)) % suggestions.value.length;
                else acceptEmoji(suggestions.value[choice.value][0]);
            } else if (event.key === "Enter" && !event.shiftKey) { event.preventDefault(); void send(); }
        }
        function dismiss(event) {
            if (!event.target.closest(".chat-compose-action")) emojiOpen.value = attachOpen.value = false;
        }
        Vue.onMounted(() => document.addEventListener("pointerdown", dismiss));
        Vue.onUnmounted(() => document.removeEventListener("pointerdown", dismiss));
        function insertEmoji(emoji) {
            emojiOpen.value = false;
            caret.value = 0;
            const input = composer.value;
            const text = composerText.value;
            const start = input?.selectionStart ?? text.length;
            const end = input?.selectionEnd ?? start;
            composerText.value = (text.slice(0, start) + emoji + text.slice(end)).slice(0, 2000);
            void Vue.nextTick(() => { input?.focus(); input?.setSelectionRange(start + emoji.length, start + emoji.length); });
        }

        function typing() {
            if (editing.value || !draft.value.trim() || Date.now() - lastTyping < 2200) return;
            lastTyping = Date.now();
            props.liveEvent?.connection?.invoke("SetTyping", props.chat.id).catch(() => {});
        }

        async function sendBatch(chatId, text, items, replyToMessageId, original) {
            const sameDraft = lastAttempt?.chatId === chatId && lastAttempt.text === text &&
                lastAttempt.replyToMessageId === replyToMessageId && lastAttempt.original === original &&
                items.length === lastAttempt.items.length && items.every((entry, i) => entry === lastAttempt.items[i]);
            const clientOperationId = sameDraft ? lastAttempt.operation : operationId();
            lastAttempt = { chatId, text, items, operation: clientOperationId, replyToMessageId, original };
            const attachmentIds = [];
            for (const entry of items)
                attachmentIds.push((await uploadDraftAttachment(entry, chatId, original)).id);
            await api("chats/" + chatId + "/messages", {
                method: "POST", data: { text, attachmentIds, clientOperationId, replyToMessageId }
            });
        }

        async function send() {
            if (sending.value || !canSend.value || !props.chat.canWrite) return;
            const chatId = props.chat.id;
            const edit = editing.value;
            if (edit && !editText.value.trim()) return;
            const original = sendOriginal.value;
            const focusWasInComposer = document.activeElement?.closest(".chat-compose-area")?.contains(composer.value);
            let sent = false;
            sending.value = true;
            error.value = "";
            try {
                if (edit) {
                    await api("messages/" + edit.id, { method: "PATCH", data: { text: editText.value.trim() } });
                    if (props.chat.id !== chatId || disposed) return;
                    sent = true;
                    cancelEdit();
                } else {
                    do {
                        const items = queued.value.slice(0, attachmentLimit);
                        await sendBatch(chatId, draft.value.trim(), items, replying.value?.id ?? null, original);
                        if (props.chat.id !== chatId || disposed) return;
                        sent = true;
                        removeQueued(items.map(entry => entry.id));
                        draft.value = "";
                        replying.value = lastAttempt = null;
                    } while (queued.value.length);
                    clearQueued();
                }
            } catch (failure) {
                if (props.chat.id === chatId && !disposed) error.value = failure.message;
            } finally {
                sending.value = false;
                if (focusWasInComposer && props.chat.id === chatId && !disposed) {
                    await Vue.nextTick();
                    if (document.activeElement === document.body || document.activeElement?.closest(".chat-compose-area")?.contains(composer.value))
                        composer.value?.focus({ preventScroll: true });
                }
                if (sent && props.chat.id === chatId && !disposed) {
                    if (edit) await refreshVisible([edit.id]);
                    else if (hasNewer.value) await load({ latest: true });
                    else { scrollEnd(); await load(); }
                    emit("updated");
                }
            }
        }

        async function startRecording() {
            if (recording.value || sending.value) return;
            error.value = "";
            const chatId = props.chat.id;
            try {
                if (!navigator.mediaDevices?.getUserMedia || !window.MediaRecorder)
                    throw new Error("Запись голоса доступна через HTTPS или localhost.");
                stream = await navigator.mediaDevices.getUserMedia({ audio: { channelCount: 1, echoCancellation: true } });
                if (disposed || props.chat.id !== chatId) {
                    stream.getTracks().forEach(track => track.stop());
                    return;
                }
                const mimeType = recordFormats.find(type => MediaRecorder.isTypeSupported(type));
                recorder = new MediaRecorder(stream, { ...(mimeType ? { mimeType } : {}), audioBitsPerSecond: 32000 });
                const parts = [];
                canceled = false;
                recordingTime.value = 0;
                recorder.ondataavailable = event => { if (event.data.size) parts.push(event.data); };
                recorder.onstop = () => {
                    if (canceled || !parts.length || disposed || props.chat.id !== chatId) return;
                    const mime = parts[0].type || mimeType || "audio/webm";
                    const extension = mime.includes("ogg") ? "ogg" : mime.includes("mp4") ? "m4a" : "webm";
                    const file = new File(parts, "voice." + extension, { type: mime });
                    enqueue([file], "voice");
                    void send();
                };
                recorder.start(500);
                recording.value = true;
                recordClock = setInterval(() => { if (++recordingTime.value >= 300) stopRecording(false); }, 1000);
            } catch (failure) {
                stopRecording(true);
                error.value = failure.name === "NotAllowedError" ? "Разрешите доступ к микрофону." : failure.message;
            }
        }

        function stopRecording(cancel) {
            canceled = cancel;
            if (recorder?.state === "recording") recorder.stop();
            stream?.getTracks().forEach(track => track.stop());
            recorder = stream = null;
            clearInterval(recordClock);
            recording.value = false;
        }

        function beginReply(message) {
            if (!message || !props.chat.canWrite || sending.value || recording.value || selectionBusy.value) return;
            clearSelection();
            cancelEdit();
            replying.value = message;
            touchAction.value = null;
            void Vue.nextTick(() => composer.value?.focus({preventScroll: true}));
        }

        function cancelEdit() {
            editing.value = null;
            editText.value = "";
            caret.value = 0;
        }

        function beginEdit(message) {
            if (!message || !props.chat.canWrite || sending.value || recording.value || selectionBusy.value) return;
            clearSelection();
            editing.value = message;
            editText.value = message.text;
            caret.value = 0;
            touchAction.value = null;
            void Vue.nextTick(() => composer.value?.focus({preventScroll: true}));
        }

        function applyPinState(ids, pinnedAtUtc) {
            patch(ids, { pinnedAtUtc });
            for (const id of ids) {
                const selected = selectedIds.get(id);
                if (selected) selected.pinnedAtUtc = pinnedAtUtc;
            }
        }

        async function changePins(items, pin) {
            if (!canPin.value || selectionBusy.value || !items.length) return;
            const chatId = props.chat.id;
            const ids = items.filter(message => !!message.pinnedAtUtc !== pin).map(message => message.id);
            if (!ids.length) return;
            pinning.value = true;
            error.value = "";
            touchAction.value = pendingDelete.value = null;
            try {
                const { pinnedAtUtc, pinnedIds } = await api("chats/" + chatId + "/messages/pin", {
                    method: "POST", data: { messageIds: ids, pin }
                });
                if (props.chat.id !== chatId || disposed) return;
                applyPinState(pinnedIds, pinnedAtUtc);
                selectedIds.clear();
                confirmDelete.value = false;
                await load();
                emit("updated");
            } catch (failure) { if (!disposed && props.chat.id === chatId) error.value = failure.message; }
            finally { pinning.value = false; }
        }

        async function deleteMessage(message) {
            if (selectionBusy.value || !deletable(message)) return;
            const chatId = props.chat.id;
            deleting.value = true;
            touchAction.value = pendingDelete.value = null;
            error.value = "";
            try {
                await api("messages/" + message.id, { method: "DELETE" });
                if (props.chat.id !== chatId || disposed) return;
                removeMessages([message.id]);
                await load();
                emit("updated");
            } catch (failure) { if (!disposed && props.chat.id === chatId) error.value = failure.message; }
            finally { deleting.value = false; }
        }

        return { clearSelection, selectionBusy, confirmDelete, canDeleteSelection, deleteSelection, replying, beginReply,
            selection, selectedIds, select, singleSelection, canPin, allPinned, changePins, copySelection,
            startMessagePress, moveMessagePress, releaseMessagePress, cancelMessagePress, clickMessage, messageContextMenu,
            resetTouchClick, suppressLongPressClick, positionMessageActions,
            suggestions, choice, updateCaret, keydown, acceptEmoji, rows, pane, body, list, onScroll, hasNewer, composer, formatting, canAttach, composerText, queued, error, loading, sending, editing, attachOpen, emojiOpen,
            recording, clockText, unreadId, highlightId, hasOlder, touchAction, pendingDelete, canSend,
            sendOriginal, draftPhotoId, draftPhotos, removeDraft, draggingFiles,
            dragEnter, dragLeave, dragOver, dropFiles, paste, completeEmoji,
            editable, deletable, load, markRead, queueFiles, insertEmoji, typing, send, startRecording,
            stopRecording, beginEdit, cancelEdit, deleteMessage, timeLabel, dayLabel };
    },
    template: `
        <section class="chat-thread" @keydown.esc="clearSelection" @click.capture="suppressLongPressClick"
            @pointerdown.capture="resetTouchClick" @pointerup.capture="releaseMessagePress" @pointercancel="cancelMessagePress"
            @dragenter="dragEnter" @dragleave="dragLeave" @dragover="dragOver" @drop="dropFiles">
            <div v-if="draggingFiles" class="draft-drop-overlay" role="status">
                <material-icon name="UploadFileOutlined" :size="28"></material-icon>Отпустите файлы, чтобы прикрепить
            </div>
            <photo-viewer v-model="draftPhotoId" :items="draftPhotos" @remove="removeDraft"></photo-viewer>
            <div class="chat-timeline" ref="pane" @scroll.passive="onScroll">
              <div class="chat-timeline-body" ref="body">
                <div v-if="hasOlder" class="chat-history-more"><button type="button" class="btn" :disabled="loading"
                    @click="load({ older: true })"><material-icon name="ExpandLessOutlined" :size="18"></material-icon>Показать предыдущие сообщения</button></div>
                <p v-if="loading && !rows.length" class="chat-empty">Загрузка сообщений…</p>
                <p v-else-if="!rows.length" class="chat-empty">Здесь пока нет сообщений</p>
                <div class="chat-timeline-items" ref="list">
                <div v-for="{ message, day, grouped, unread } in rows" :key="message.id"
                    class="chat-timeline-row" :data-timeline-id="message.id">
                    <div v-if="day" class="chat-divider"><span>{{ dayLabel(message.sentAtUtc) }}</span></div>
                    <div v-if="unread" class="chat-divider chat-unread"><span>Непрочитанные</span></div>
                    <div v-if="message.isSystem" class="chat-system">
                        <material-icon name="InfoOutlined" :size="17" aria-hidden="true"></material-icon>
                        <span>{{ message.text }}</span><time>{{ timeLabel(message.sentAtUtc) }}</time></div>
                    <article v-else class="chat-message" :class="{ 'message-selected': selectedIds.has(message.id), 'chat-grouped': grouped, 'chat-target': highlightId === message.id }"
                        @click.capture="clickMessage($event, message)" @keydown.space.self.prevent="select(message)"
                        @pointerdown="startMessagePress($event, message)" @pointermove="moveMessagePress"
                        @pointerenter="positionMessageActions($event.currentTarget)" @focusin="positionMessageActions($event.currentTarget)"
                        :data-message-id="message.id" tabindex="0" @pointerleave="cancelMessagePress(); touchAction = null"
                        @contextmenu.prevent="messageContextMenu($event, message)">
                        <message-content :message="message" :grouped="grouped" :presence="presence" :me="me" @reply-target="load({around:$event})" @photo-jump="load({around:$event.messageId})"></message-content>
                        <div v-if="!selection.length" class="chat-message-actions" :class="{ 'chat-actions-open': touchAction === message.id }">
                            <ui-outlet name="context.message" :context="{messageId:message.id}"></ui-outlet>
                            <icon-button v-if="chat.canWrite && editable(message) && message.text" icon="EditOutlined" label="Редактировать" @click="beginEdit(message)"></icon-button>

                            <icon-button v-if="chat.canWrite" icon="MessageReply" label="Ответить" @click="beginReply(message)"></icon-button>
                            <icon-button icon="MessageForward" label="Переслать" @click="touchAction = null; $emit('forward', message)"></icon-button>
                            <icon-button v-if="canPin" icon="PushPinOutlined" :disabled="selectionBusy"
                                :label="message.pinnedAtUtc ? 'Открепить' : 'Закрепить'" :active="!!message.pinnedAtUtc"
                                @click="changePins([message], !message.pinnedAtUtc)"></icon-button>
                            <icon-button v-if="deletable(message)" icon="DeleteOutlineOutlined" label="Удалить" danger @click="pendingDelete = message.id"></icon-button>
                        </div>
                        <div v-if="pendingDelete === message.id" class="chat-delete-confirm">
                            <span>Удалить сообщение?</span><icon-button icon="DeleteOutlineOutlined" label="Удалить" danger @click="deleteMessage(message)"></icon-button>
                            <icon-button icon="CloseOutlined" label="Отмена" @click="pendingDelete = null"></icon-button></div>
                    </article>
                </div>
                </div>
                <div v-if="hasNewer" class="chat-history-more">
                    <button type="button" class="btn" :disabled="loading" @click="load({ newer: true })">
                        <material-icon name="ExpandMoreOutlined" :size="18"></material-icon>Следующие сообщения
                    </button>
                    <icon-button icon="ArrowDownwardOutlined" label="К последним сообщениям" :disabled="loading"
                        @click="load({ latest: true })"></icon-button>
                </div>
              </div>
            </div>
            <div class="chat-typing" role="status">{{ typists?.length ? typists.join(', ') + (typists.length === 1 ? ' печатает…' : ' печатают…') : '' }}</div>
            <p v-if="error" class="feedback chat-thread-error" data-kind="error" role="alert">{{ error }}</p>
            <draft-attachments v-if="queued.length" v-show="chat.canWrite && !editing"
                :class="{ 'chat-hidden-draft': selection.length }" :inert="selection.length > 0"
                :entries="queued" v-model:original="sendOriginal" :busy="sending"
                @preview="draftPhotoId = $event" @remove="removeDraft"></draft-attachments>
            <div class="chat-compose-area" :class="{ 'has-selection': selection.length }">
                <div v-if="selection.length" class="selection-bar" role="toolbar" aria-label="Выбранные сообщения">
                    <icon-button icon="CloseOutlined" label="Снять выделение" :disabled="selectionBusy" @click="clearSelection"></icon-button>
                    <b>{{ confirmDelete ? 'Удалить выбранное?' : 'Выбрано ' + selection.length }}</b>
                    <div class="selection-actions">
                        <template v-if="!confirmDelete">
                            <icon-button v-if="singleSelection && chat.canWrite && editable(singleSelection) && singleSelection.text"
                                icon="EditOutlined" label="Редактировать" :disabled="selectionBusy || sending || recording"
                                @click="beginEdit(singleSelection)"></icon-button>
                            <icon-button icon="ContentCopyOutlined" label="Копировать выбранное" :disabled="selectionBusy" @click="copySelection"></icon-button>
                            <icon-button v-if="singleSelection && chat.canWrite" icon="MessageReply" label="Ответить"
                                :disabled="selectionBusy || sending || recording" @click="beginReply(singleSelection)"></icon-button>
                            <icon-button icon="MessageForward" label="Переслать выбранное" :disabled="selectionBusy"
                                @click="$emit('forward', selection.slice()); clearSelection()"></icon-button>
                            <icon-button v-if="canPin" icon="PushPinOutlined" :active="allPinned" :disabled="selectionBusy"
                                :label="(allPinned ? 'Открепить' : 'Закрепить') + (singleSelection ? '' : ' выбранное')"
                                @click="changePins(selection, !allPinned)"></icon-button>
                        </template>
                        <icon-button v-if="canDeleteSelection" :icon="confirmDelete ? 'CheckOutlined' : 'DeleteOutlineOutlined'" danger
                            :disabled="selectionBusy" :label="confirmDelete ? 'Подтвердить удаление' : 'Удалить выбранное'" @click="deleteSelection"></icon-button>
                    </div>
                </div>
                <div v-if="chat.canWrite" :class="{ 'chat-hidden-draft': selection.length }" :inert="selection.length > 0">
                    <div v-if="editing" class="chat-edit-label"><span>Редактирование сообщения</span>
                        <icon-button icon="CloseOutlined" label="Отменить редактирование" @click="cancelEdit"></icon-button></div>
                    <div v-else-if="replying" class="chat-edit-label chat-reply-draft">
                        <material-icon name="MessageReply" :size="18"></material-icon>
                        <span><b>{{ replying.senderName }}</b><small>{{ replying.text || 'Вложение' }}</small></span>
                        <icon-button icon="CloseOutlined" label="Отменить ответ" @click="replying = null"></icon-button>
                    </div>
                    <composer-input>
                        <template #attachments><div v-if="!editing && !recording" class="chat-compose-action">
                            <icon-button icon="AddOutlined" label="Добавить вложение" :active="attachOpen" @click="attachOpen = !attachOpen; emojiOpen = false"></icon-button>
                            <div v-if="attachOpen" class="chat-flyout chat-attach-menu">
                                <label><material-icon name="ImageOutlined" :size="20"></material-icon> Фото
                                    <input type="file" multiple accept="image/png,image/jpeg,image/gif,image/webp,image/avif" @change="queueFiles($event, 'image')"></label>
                                <label><material-icon name="AttachFileOutlined" :size="20"></material-icon> Файл
                                    <input type="file" multiple @change="queueFiles($event, 'file')"></label>
                                <label><material-icon name="UploadFileOutlined" :size="20"></material-icon> Определить формат
                                    <input type="file" multiple @change="queueFiles($event, null)"></label>
                            </div>
                        </div></template>
                        <template v-if="recording">
                            <span class="chat-recording" role="status">● Запись {{ clockText }}</span>
                            <icon-button icon="DeleteOutlineOutlined" label="Удалить запись" danger @click="stopRecording(true)"></icon-button>
                            <icon-button icon="SendOutlined" label="Отправить голосовое" @click="stopRecording(false)"></icon-button>
                        </template>
                        <template v-else>
                            <div v-if="suggestions.length" class="chat-flyout emoji-suggest"><button v-for="([symbol,,aliases], i) in suggestions" :key="symbol" type="button" class="chat-icon-btn" :class="{ 'chat-active': i === choice }" :title="aliases[0]" @pointerdown.prevent @click="acceptEmoji(symbol)">{{ symbol }}</button></div>
                            <textarea ref="composer" v-model="composerText" maxlength="2000" rows="1" :disabled="sending"
                                placeholder="Сообщение" aria-label="Сообщение"
                                @beforeinput="completeEmoji" @input="typing(); updateCaret()" @click="updateCaret" @keydown="keydown" @paste="paste"
                                @contextmenu="formatting?.open($event)"></textarea>
                            <ui-outlet name="chat.composer"></ui-outlet>
                        <div class="chat-compose-action"><icon-button icon="SentimentSatisfiedAltOutlined" label="Эмодзи" :active="emojiOpen"
                                @click="emojiOpen = !emojiOpen; attachOpen = false"></icon-button>
                                <emoji-picker v-if="emojiOpen" @pick="insertEmoji"></emoji-picker></div>
                            <icon-button v-if="canSend || editing" icon="SendOutlined" :label="editing ? 'Сохранить сообщение' : 'Отправить'"
                                :disabled="sending || !canSend" @click="send"></icon-button>
                            <icon-button v-else icon="MicOutlined" label="Записать голосовое" :disabled="sending" @click="startRecording"></icon-button>
                        </template>
                    </composer-input>
                </div>
                <p v-else class="chat-empty chat-read-only" :class="{ 'chat-hidden-draft': selection.length }"
                    :inert="selection.length > 0">Отправка сообщений недоступна</p>
            </div>
            <message-format-menu ref="formatting" :input="composer" :allow-files="canAttach()"
                @error="error = $event"></message-format-menu>
        </section>`
};
