import UiOutlet from "../modules/UiOutlet.js";
import { api } from "../chat-api.js";
import IconButton from "../../components/IconButton.js";
import { compareRoles } from "./role-order.js";

const permissionFields = [
    { key: "canWrite", label: "Отправлять сообщения", icon: "ChatBubbleOutlineOutlined" },
    { key: "canConnect", label: "Подключаться к звонкам", icon: "CallOutlined" },
    { key: "canSpeak", label: "Говорить", icon: "MicNoneOutlined" },
    { key: "canShare", label: "Показывать экран и камеру", icon: "ScreenShareOutlined" }
];

export default {
    components: { UiOutlet, IconButton },
    props: { person: Object, space: Object, chat: Object, me: Object, actor: Object, point: Object },
    emits: ["close", "changed"],
    setup(props, { emit }) {
        const root = Vue.ref(null);
        const page = Vue.ref("");
        const error = Vue.ref("");
        const busy = Vue.ref(false);
        const roles = Vue.ref([]);
        const deleting = Vue.ref("");
        const openProfile = Vue.inject("openProfile", null);
        const protectedPerson = Vue.computed(() => props.person.userId === props.me.id ||
            props.person.role === "owner" || props.person.userId === props.space?.ownerId ||
            !props.me.isAdmin && (props.person.isServerAdmin ||
                !props.space?.canManageAdministrativeRoles && props.person.roles?.some(role => role.canAdminister)));
        const canAssign = Vue.computed(() => !!props.space && (props.space.canManage || props.me.isAdmin));
        const canModerate = Vue.computed(() => props.chat.type !== "direct" && (props.chat.canManage || props.me.isAdmin)
            && !protectedPerson.value && (props.person.role !== "moderator" || props.actor?.role === "owner" || props.me.isAdmin));
        const canRemoveFromSpace = Vue.computed(() => props.space?.canManageMembers && !protectedPerson.value
            && (props.person.role !== "moderator" || props.space.canManageAdministrativeRoles));
        const canRemoveFromChat = Vue.computed(() => canModerate.value
            && (props.person.role !== "moderator" || props.actor?.role === "owner" || props.me.isAdmin));
        const fields = Vue.computed(() => permissionFields.filter(field => props.chat.type === "channel"
            ? field.key === "canWrite" : props.chat.type !== "room" || field.key !== "canWrite"));
        const permissions = Vue.reactive({});
        Vue.watch(() => props.person, person => {
            for (const { key } of permissionFields) permissions[key] = !!person[key];
        }, { immediate: true });

        function position() {
            if (!root.value) return;
            const { width, height } = root.value.getBoundingClientRect();
            root.value.style.left = `${Math.max(8, Math.min(props.point.x, innerWidth - width - 8))}px`;
            root.value.style.top = `${Math.max(8, Math.min(props.point.y, innerHeight - height - 8))}px`;
        }
        const dimensions = new ResizeObserver(position);
        function outside(event) {
            if (!root.value?.contains(event.target) && !event.target.closest?.(".participant-menu-trigger[aria-expanded=true]"))
                emit("close", false);
        }
        function esc(event) {
            if (event.key !== "Escape") return;
            event.stopPropagation();
            event.preventDefault();
            if (page.value || deleting.value) back();
            else emit("close", true);
        }
        function focusFirst() { Vue.nextTick(() => root.value?.querySelector("button:not(:disabled)")?.focus()); }
        Vue.onMounted(() => {
            position();
            dimensions.observe(root.value);
            addEventListener("pointerdown", outside, true);
            addEventListener("keydown", esc, true);
            addEventListener("resize", position);
            focusFirst();
        });
        Vue.watch(() => props.point, position);
        Vue.onUnmounted(() => {
            dimensions.disconnect();
            removeEventListener("pointerdown", outside, true);
            removeEventListener("keydown", esc, true);
            removeEventListener("resize", position);
        });

        async function change(action) {
            if (busy.value) return;
            busy.value = true;
            error.value = "";
            try { await action(); return true; }
            catch (failure) { error.value = failure.message; return false; }
            finally { busy.value = false; }
        }

        function back() {
            page.value = deleting.value = error.value = "";
            focusFirst();
        }
        async function openRoles() {
            page.value = "roles";
            focusFirst();
            await change(async () => { roles.value = (await api(`spaces/${props.space.id}/roles`)).sort(compareRoles); });
        }
        function openPermissions() {
            page.value = "permissions";
            focusFirst();
        }
        function showProfile() {
            emit("close", false);
            openProfile?.(props.person.userId);
        }
        const assigned = Vue.computed(() => new Set(props.person.roles?.map(role => role.id)));
        async function setRole(role, event) {
            const success = await change(() => api(`spaces/${props.space.id}/roles/${role.id}/members/${props.person.userId}`, {
                method: "PUT", data: { assigned: event.target.checked }
            }));
            if (success) emit("changed");
            else event.target.checked = assigned.value.has(role.id);
        }
        async function setPermission(key, event) {
            const value = event.target.checked;
            const success = await change(() => api(`chats/${props.chat.id}/members/${props.person.userId}/permissions`, {
                method: "PATCH", data: { [key]: value }
            }));
            if (success) { permissions[key] = value; emit("changed"); }
            else event.target.checked = permissions[key];
        }
        async function remove() {
            const resource = deleting.value === "space" ? `spaces/${props.space.id}` : `chats/${props.chat.id}`;
            const success = await change(() => api(`${resource}/members/${props.person.userId}`, { method: "DELETE" }));
            if (success) { emit("close", false); emit("changed"); }
        }
        return { root, page, error, busy, roles, deleting, canAssign, canModerate, canRemoveFromSpace, canRemoveFromChat,
            fields, permissions, back, openRoles, openPermissions, showProfile, assigned, setRole, setPermission, remove };
    },
    template: `
      <div ref="root" class="participant-menu chat-flyout" role="group" :aria-label="'Действия для ' + person.displayName">
        <div v-if="page || deleting" class="participant-menu-head">
          <icon-button icon="ArrowBackOutlined" label="Назад" :disabled="busy" @click="back"></icon-button>
          <strong>{{ deleting ? 'Исключить участника' : page === 'roles' ? 'Роли пространства' : 'Разрешения' }}</strong>
        </div>
        <template v-if="deleting">
          <p>{{ person.displayName || person.userName }} · {{ deleting === 'space' ? space.name : chat.name }}</p>
          <button type="button" class="chat-list-row chat-danger" :disabled="busy" @click="remove">
            <material-icon name="PersonRemoveOutlined" :size="18"></material-icon>Подтвердить
          </button>
        </template>
        <template v-else-if="page === 'roles'">
          <label v-for="role in roles" :key="role.id" class="participant-role-option checkbox-row">
            <span class="space-role-dot" :style="{backgroundColor:role.color}"></span><span>{{ role.name }}</span>
            <input class="checkbox" type="checkbox" :checked="assigned.has(role.id)" :disabled="busy || role.canAdminister && !space.canManageAdministrativeRoles"
              @change="setRole(role, $event)">
          </label>
          <p v-if="!roles.length && !busy" class="text-muted">Ролей пока нет</p>
        </template>
        <template v-else-if="page === 'permissions'">
          <p class="participant-permissions-title text-muted">{{ chat.name }}</p>
          <label v-for="field in fields" :key="field.key" class="participant-role-option checkbox-row">
            <material-icon :name="field.icon" :size="18"></material-icon><span>{{ field.label }}</span>
            <input class="checkbox" type="checkbox" :checked="permissions[field.key]" :disabled="busy" @change="setPermission(field.key, $event)">
          </label>
        </template>
        <template v-else>
          <ui-outlet name="context.user" :context="{userId:person.userId}" @open="$emit('close')"></ui-outlet>
          <button type="button" class="chat-list-row" @click="showProfile">
            <material-icon name="PersonOutlineOutlined" :size="18"></material-icon>Профиль
          </button>
          <button v-if="canAssign" type="button" class="chat-list-row" @click="openRoles">
            <material-icon name="BadgeOutlined" :size="18"></material-icon>Роли<material-icon name="ChevronRightOutlined" :size="18"></material-icon>
          </button>
          <button v-if="canModerate" type="button" class="chat-list-row" @click="openPermissions">
            <material-icon name="TuneOutlined" :size="18"></material-icon>Разрешения<material-icon name="ChevronRightOutlined" :size="18"></material-icon>
          </button>
          <button v-if="canRemoveFromChat" type="button" class="chat-list-row chat-danger" @click="deleting = 'chat'">
            <material-icon name="PersonRemoveOutlined" :size="18"></material-icon>{{ chat.type === 'group' ? 'Исключить из чата' : chat.type === 'room' ? 'Исключить из комнаты' : 'Исключить из канала' }}
          </button>
          <button v-if="canRemoveFromSpace" type="button" class="chat-list-row chat-danger" @click="deleting = 'space'">
            <material-icon name="PersonRemoveOutlined" :size="18"></material-icon>Исключить из пространства
          </button>
        </template>
        <p v-if="error" class="feedback" data-kind="error" role="alert">{{ error }}</p>
      </div>`
};
