import Avatar from "../components/Avatar.js";
import IconButton from "../../components/IconButton.js";
import InlineChannelName from "./InlineChannelName.js";
import { api } from "../chat-api.js";

export default {
    components: { Avatar, IconButton, InlineChannelName },
    props: {
        space: Object, groups: Array, sections: Array, selected: String,
        filtered: Boolean, participants: Function
    },
    emits: ["select", "changed", "delete-section", "delete-channel", "error"],
    setup(props, { emit, expose }) {
        const root = Vue.ref(null);
        const collapsed = Vue.reactive(new Set());
        const editor = Vue.ref(null);
        const pending = Vue.ref(false);
        const editorError = Vue.ref("");
        const dragged = Vue.ref(null);
        const marker = Vue.ref(null);
        let clickTimer;

        function begin(type, key, name) {
            if (pending.value) return;
            clearTimeout(clickTimer);
            editorError.value = "";
            editor.value = { type, key, name };
            if (type !== "channel") collapsed.delete(key);
        }

        function createSection() {
            const base = "Новый раздел";
            let name = base, next = 2;
            while (props.sections.includes(name)) name = base + " " + next++;
            begin("create", "", name);
        }
        expose({ createSection });

        function cancelEditor(refocus = false) {
            const item = editor.value;
            editor.value = null;
            editorError.value = "";
            if (refocus && item) Vue.nextTick(() => {
                if (item.type === "create") {
                    root.value?.closest(".chat-sidebar")?.querySelector("[data-create-section]")?.focus();
                } else {
                    const attribute = item.type === "section" ? "data-section-title" : "data-channel-key";
                    root.value?.querySelector("[" + attribute + '="' + CSS.escape(item.key) + '"]')?.focus();
                }
            });
        }

        async function sectionAction(operation, name, target, channelId, before) {
            await api("spaces/" + props.space.id + "/sections", {
                method: "POST", data: { operation, name, target, channelId, before }
            });
        }

        async function saveName(name) {
            const item = editor.value;
            if (!item || pending.value) return;
            if (item.type !== "create" && item.name === name) { cancelEditor(true); return; }
            pending.value = true;
            editorError.value = "";
            try {
                if (item.type === "channel") {
                    await api("chats/" + item.key, { method: "PATCH", data: { name } });
                } else if (item.type === "create") {
                    await sectionAction("create", name);
                } else {
                    await sectionAction("rename", item.key, name);
                }
                emit("changed");
                cancelEditor();
            } catch (failure) { editorError.value = failure.message; }
            finally { pending.value = false; }
        }

        function singleClick(event, canEdit, action) {
            if (event.detail > 1) return;
            clearTimeout(clickTimer);
            if (canEdit && event.detail === 1 && event.pointerType !== "touch")
                clickTimer = setTimeout(action, 330);
            else action();
        }

        function clickSection(event, title) {
            singleClick(event, props.space.canManage, () => {
                if (collapsed.has(title)) collapsed.delete(title);
                else collapsed.add(title);
            });
        }

        function clickChannel(event, channel) {
            singleClick(event, channel.canManage, () => emit("select", channel));
        }

        const canDrag = Vue.computed(() => props.space.canManage && !props.filtered && !editor.value && !pending.value);
        const showUngrouped = Vue.computed(() => dragged.value?.kind === "channel");
        function dragStart(event, kind, key) {
            if (!canDrag.value) { event.preventDefault(); return; }
            clearTimeout(clickTimer);
            dragged.value = { kind, key };
            event.dataTransfer.effectAllowed = "move";
            event.dataTransfer.setData("text/plain", key);
        }

        function dragEnd() {
            dragged.value = null;
            marker.value = null;
        }

        function edgeOf(event) {
            const bounds = event.currentTarget.getBoundingClientRect();
            const topHalf = event.clientY < bounds.top + bounds.height / 2;
            return topHalf ? "before" : "after";
        }

        function targetAt(event, kind, key, title) {
            const item = dragged.value;
            if (!item || kind === item.kind && key === item.key) return null;
            if (item.kind === "section") {
                if (!title && kind !== "end") return null;
                if (title === item.key) return null;
                return { kind: kind === "end" ? "end" : "section", key: title, edge: kind === "section" ? edgeOf(event) : kind === "end" ? "after" : "before" };
            }
            if (kind === "channel") return { kind, key, title, edge: edgeOf(event) };
            const last = kind === "end" ? props.groups.at(-1)?.[0] ?? "" : title;
            return { kind, key, title: last, edge: kind === "section" ? "before" : "after" };
        }

        function dragOver(event, kind, key, title = key) {
            const target = targetAt(event, kind, key, title);
            marker.value = target;
            if (!target) return;
            event.preventDefault();
            event.dataTransfer.dropEffect = "move";
        }

        function dropMark(kind, key) {
            return marker.value?.kind === kind && marker.value.key === key ? marker.value.edge : undefined;
        }

        async function drop(event, kind, key, title = key) {
            const target = targetAt(event, kind, key, title);
            const item = dragged.value;
            dragEnd();
            if (!target || !item) return;
            event.preventDefault();
            try {
                if (item.kind === "section") {
                    const index = props.sections.indexOf(target.key);
                    const before = target.kind === "end" ? "" :
                        props.sections[index + (target.edge === "after" ? 1 : 0)] ?? "";
                    if (before === item.key) return;
                    await sectionAction("move", item.key, before);
                } else {
                    const siblings = props.groups.find(group => group[0] === target.title)?.[1] ?? [];
                    const index = siblings.findIndex(chat => chat.id === target.key);
                    const nextIndex = index + (target.edge === "after" ? 1 : 0);
                    const before = target.kind === "channel" ? siblings[nextIndex]?.id :
                        target.kind === "section" ? siblings[0]?.id : null;
                    if (before === item.key) return;
                    await sectionAction("channel", target.title, null, item.key, before);
                }
                emit("changed");
            } catch (failure) { emit("error", failure.message); }
        }

        Vue.onUnmounted(() => clearTimeout(clickTimer));
        return {
            root, collapsed, editor, pending, editorError, cancelEditor, begin, saveName, clickSection, clickChannel,
            canDrag, showUngrouped, dragged, dragStart, dragEnd, dragOver, dropMark, drop
        };
    },
    template: `<div ref="root" class="space-channel-list" @dragend="dragEnd">
        <div v-for="[title, channels] in groups" :key="title" v-show="title || channels.length || showUngrouped" class="chat-channel-group"
            @dragover.stop="dragOver($event, 'group', title)" @drop.stop="drop($event, 'group', title)">
            <inline-channel-name v-if="editor?.type === 'section' && editor.key === title"
                :name="editor.name" label="Название раздела" :limit="60" :busy="pending" :error="editorError"
                @save="saveName" @cancel="cancelEditor"></inline-channel-name>
            <div v-else-if="title" class="section-heading channel-drop-target" :data-drop-edge="dropMark('section', title)"
                :draggable="canDrag && sections.includes(title)"
                @dragstart.stop="dragStart($event, 'section', title)"
                @dragover.stop="dragOver($event, 'section', title)" @drop.stop="drop($event, 'section', title)">
                <button type="button" class="chat-category" :data-section-title="title" :aria-expanded="!collapsed.has(title)"
                    @click="clickSection($event, title)" @dblclick="space.canManage && begin('section', title, title)">
                    <material-icon :name="collapsed.has(title) ? 'ChevronRightOutlined' : 'ExpandMoreOutlined'" :size="16"></material-icon>
                    <span>{{ title }}</span>
                </button>
                <div v-if="space.canManage && sections.includes(title)" class="channel-row-actions">
                    <icon-button icon="EditOutlined" label="Переименовать раздел" @click="begin('section', title, title)"></icon-button>
                    <icon-button danger icon="DeleteOutlineOutlined" label="Удалить раздел" @click="$emit('delete-section', title)"></icon-button>
                </div>
            </div>
            <div v-if="!title && !channels.length && showUngrouped" class="channel-drop-target channel-drop-area"
                :data-drop-edge="dropMark('group', '')" aria-label="Переместить без раздела"></div>
            <template v-if="!collapsed.has(title)" v-for="channel in channels" :key="channel.id">
                <inline-channel-name v-if="editor?.type === 'channel' && editor.key === channel.id"
                    :name="editor.name" label="Название канала" :limit="100" :busy="pending" :error="editorError"
                    @save="saveName" @cancel="cancelEditor"></inline-channel-name>
                <div v-else class="chat-channel-row channel-drop-target" :data-drop-edge="dropMark('channel', channel.id)"
                    @dragover.stop="dragOver($event, 'channel', channel.id, title)" @drop.stop="drop($event, 'channel', channel.id, title)">
                    <button type="button" class="chat-list-row chat-channel" :data-channel-key="channel.id" :draggable="canDrag"
                        :aria-current="selected === channel.id ? 'page' : null" @dragstart.stop="dragStart($event, 'channel', channel.id)"
                        @click="clickChannel($event, channel)" @dblclick="channel.canManage && begin('channel', channel.id, channel.name)">
                        <material-icon :name="channel.type === 'room' ? 'VolumeUpOutlined' : 'TagOutlined'" :size="19"></material-icon>
                        <span><b>{{ channel.icon ? channel.icon + ' ' : '' }}{{ channel.name }}</b></span>
                        <small v-if="channel.unreadCount" class="chat-count">{{ channel.unreadCount > 99 ? '99+' : channel.unreadCount }}</small>
                    </button>
                    <div v-if="channel.canManage" class="channel-row-actions">
                        <icon-button icon="EditOutlined" label="Переименовать канал" @click="begin('channel', channel.id, channel.name)"></icon-button>
                        <icon-button danger icon="DeleteOutlineOutlined" label="Удалить канал" @click="$emit('delete-channel', channel)"></icon-button>
                    </div>
                </div>
                <div v-for="person in participants(channel.id)" :key="person.userId" class="chat-room-person">
                    <avatar :id="person.userId" :name="person.name" :version="person.avatarVersion" :size="22"></avatar><span>{{ person.name }}</span>
                    <material-icon v-if="person.deafened || person.muted || person.soundLocked || person.microphoneLocked"
                      :name="person.deafened || person.soundLocked ? 'HeadsetOffOutlined' : 'MicOffOutlined'" :size="16"
                      :class="{ 'call-server-locked': person.soundLocked || !person.deafened && person.microphoneLocked }"
                      :title="person.soundLocked ? 'Звук отключён модератором' : person.microphoneLocked ? 'Микрофон отключён модератором' : null"></material-icon>
                    <material-icon v-if="person.camera" name="VideocamOutlined" :size="16"></material-icon>
                    <material-icon v-if="person.sharing" name="ScreenShareOutlined" :size="16"></material-icon>
                </div>
            </template>
        </div>
        <inline-channel-name v-if="editor?.type === 'create'"
            :name="editor.name" label="Название раздела" :limit="60" :busy="pending" :error="editorError"
            @save="saveName" @cancel="cancelEditor"></inline-channel-name>
        <p v-else-if="groups.every(group => !group[0] && !group[1].length)" class="chat-empty">Каналов пока нет</p>
        <div v-if="dragged" class="channel-drop-target channel-drop-area" :data-drop-edge="dropMark('end', '')"
            @dragover.stop="dragOver($event, 'end', '')" @drop.stop="drop($event, 'end', '')"></div>
    </div>`
};

