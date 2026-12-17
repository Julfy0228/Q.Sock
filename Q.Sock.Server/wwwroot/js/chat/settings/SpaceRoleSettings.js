import { api } from "../chat-api.js";
import ColorPicker from "../../components/ColorPicker.js";
import IconButton from "../../components/IconButton.js";
import TextField from "../../components/TextField.js";

const emptyId = "00000000-0000-0000-0000-000000000000";
const defaultColor = "#579bdb";

export default {
    components: { ColorPicker, IconButton, TextField },
    props: { spaceId: { type: String, required: true }, canManageAdministrativeRoles: Boolean },
    emits: ["back", "changed"],
    setup(props, { emit }) {
        const roles = Vue.ref([]);
        const draft = Vue.ref(null);
        const error = Vue.ref("");
        const busy = Vue.ref(false);
        const deletePending = Vue.ref(false);
        const route = () => `spaces/${props.spaceId}/roles`;

        async function run(action) {
            if (busy.value) return;
            busy.value = true;
            error.value = "";
            try { await action(); }
            catch (failure) { error.value = failure.message; }
            finally { busy.value = false; }
        }

        async function load() { roles.value = await api(route()); }
        Vue.onMounted(() => run(load));

        function edit(role) {
            error.value = "";
            deletePending.value = false;
            draft.value = role ? { ...role, color: role.color || defaultColor, colorsName: !!role.color } : {
                id: emptyId, name: "", mentionId: "", color: defaultColor, colorsName: false, separateSection: false, canAdminister: false
            };
        }

        function save() {
            return run(async () => {
                const { id, name, mentionId, color, colorsName, separateSection, canAdminister } = draft.value;
                await api(route(), {
                    method: "POST",
                    data: {
                        id, name: name.trim(), mentionId: mentionId?.trim() || "", color: colorsName ? color : null, separateSection, canAdminister,
                        position: roles.value.find(role => role.id === id)?.position ?? Math.min(1000, (roles.value[0]?.position ?? 0) + 1)
                    }
                });
                draft.value = null;
                emit("changed");
                await load();
            });
        }

        function move(index, offset) {
            return run(async () => {
                const ids = roles.value.map(role => role.id);
                [ids[index], ids[index + offset]] = [ids[index + offset], ids[index]];
                try {
                    await api(route() + "/order", { method: "PUT", data: ids });
                    emit("changed");
                } finally { await load(); }
            });
        }

        function remove() {
            if (!deletePending.value) { deletePending.value = true; return; }
            return run(async () => {
                await api(route() + "/" + draft.value.id, { method: "DELETE" });
                draft.value = null;
                emit("changed");
                await load();
            });
        }

        return { roles, draft, error, busy, deletePending, emptyId, edit, save, move, remove };
    },
    template: `
      <div class="space-role-settings form">
        <div class="space-role-heading">
          <icon-button icon="ArrowBackOutlined" label="Назад" :disabled="busy" @click="$emit('back')"></icon-button>
          <strong>Роли пространства</strong>
          <icon-button icon="AddOutlined" label="Создать роль" :disabled="busy || roles.length >= 1000" @click="edit()"></icon-button>
        </div>
        <div v-if="roles.length" class="space-role-list">
          <div v-for="(role, index) in roles" :key="role.id" class="space-role-row">
            <button type="button" class="chat-list-row" :aria-pressed="draft?.id === role.id" :disabled="busy || role.canAdminister && !canManageAdministrativeRoles" @click="edit(role)">
              <span class="space-role-dot" :style="{ backgroundColor: role.color }"></span><b>{{ role.name }}</b>
              <material-icon v-if="role.canAdminister" name="AdminPanelSettingsOutlined" :size="17" aria-label="Административная роль"></material-icon>
            </button>
            <icon-button icon="ArrowUpwardOutlined" :label="'Выше: ' + role.name" :disabled="busy || index === 0" @click="move(index, -1)"></icon-button>
            <icon-button icon="ArrowDownwardOutlined" :label="'Ниже: ' + role.name" :disabled="busy || index + 1 === roles.length" @click="move(index, 1)"></icon-button>
          </div>
        </div>
        <p v-else-if="!busy" class="text-muted">Ролей пока нет</p>
        <form v-if="draft" class="form space-role-editor" :key="draft.id" @submit.prevent="save">
          <text-field v-model="draft.name" label="Название роли" placeholder="Например, Организаторы"
            icon="BadgeOutlined" maxlength="64" required></text-field>
          <text-field v-model="draft.mentionId" label="ID упоминания" placeholder="Например, organizers"
            icon="AlternateEmailOutlined" maxlength="32"></text-field>
          <small v-if="draft.id !== emptyId" class="text-muted">Упоминание <code>@{{ draft.mentionId || 'role-' + draft.id.replaceAll('-', '') }}</code></small>
          <label class="checkbox-row"><input class="checkbox" type="checkbox" v-model="draft.colorsName">Окрашивать имя участника</label>
          <color-picker v-if="draft.colorsName" v-model="draft.color" label="Цвет имени"></color-picker>
          <label class="checkbox-row"><input class="checkbox" type="checkbox" v-model="draft.separateSection">Показывать участников отдельно</label>
          <label v-if="canManageAdministrativeRoles" class="checkbox-row">
            <input class="checkbox" type="checkbox" v-model="draft.canAdminister">Администрирование пространства
          </label>
          <div class="space-role-actions">
            <button type="submit" class="btn" :disabled="busy || !draft.name.trim()">
              <material-icon name="CheckOutlined" :size="18"></material-icon>Сохранить
            </button>
            <button v-if="draft.id !== emptyId" type="button" class="btn chat-danger" :disabled="busy" @click="remove">
              <material-icon name="DeleteOutlineOutlined" :size="18"></material-icon>{{ deletePending ? 'Подтвердить удаление' : 'Удалить роль' }}
            </button>
            <icon-button icon="CloseOutlined" label="Отменить редактирование" :disabled="busy" @click="draft = null"></icon-button>
          </div>
        </form>
        <p v-if="error" class="feedback" data-kind="error" role="alert">{{ error }}</p>
      </div>`
};
