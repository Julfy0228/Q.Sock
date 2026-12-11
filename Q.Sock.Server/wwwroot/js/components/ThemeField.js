export default {
    props: { palette: Boolean },
    setup() {
        const themes = Vue.getCurrentInstance().appContext.config.globalProperties.$themes;
        const field = Vue.ref(null);
        const trigger = Vue.ref(null);
        const expanded = Vue.ref(false);
        const error = Vue.ref("");
        const listId = Vue.useId();
        const choices = Vue.computed(() => [...themes.presets, ...themes.custom]);
        const selected = Vue.computed(() => choices.value.find(theme => theme.id === themes.mode) ?? themes.presets[0]);

        function close(restoreFocus = false) {
            if (!expanded.value) return;
            expanded.value = false;
            if (restoreFocus) trigger.value?.focus();
        }
        function dismiss(event) {
            if (!expanded.value) return;
            event.stopPropagation();
            event.preventDefault();
            close(true);
        }
        function outside(event) {
            if (!field.value?.contains(event.target)) close();
        }
        function focusOut(event) {
            if (event.relatedTarget && !field.value?.contains(event.relatedTarget)) close();
        }
        function pick(id) {
            themes.mode = id;
            error.value = "";
            close(true);
        }
        async function remove(id) {
            try {
                window.qsockThemes.removePalette(id);
                const row = choices.value.findIndex(theme => theme.id === id);
                themes.custom = window.qsockThemes.choices;
                if (themes.mode === id) themes.mode = "system";
                error.value = "";
                await Vue.nextTick();
                field.value?.querySelectorAll(".theme-choice-pick")[Math.min(row, choices.value.length - 1)]?.focus();
            } catch (failure) {
                error.value = failure.message;
            }
        }
        Vue.onMounted(() => document.addEventListener("pointerdown", outside));
        Vue.onUnmounted(() => document.removeEventListener("pointerdown", outside));
        return { themes, field, trigger, expanded, listId, choices, selected, error, dismiss, focusOut, pick, remove };
    },
    template: `<div ref="field" class="theme-field" @focusout="focusOut" @keydown.esc="dismiss">
        <span class="field">
            <span><material-icon v-if="palette" name="PaletteOutlined" :size="21" aria-hidden="true"></material-icon><template v-else>Тема</template></span>
            <span class="theme-choice-wrap">
                <button ref="trigger" class="select theme-choice-trigger" type="button" :aria-expanded="expanded" :aria-controls="listId"
                        :aria-label="'Тема ' + selected.name" @click="expanded = !expanded">
                    <span>{{ selected.name }}</span><material-icon name="ExpandMoreOutlined" :size="18"></material-icon>
                </button>
                <ul :id="listId" v-show="expanded" class="theme-choice-list" aria-label="Темы">
                    <li v-for="theme in choices" :key="theme.id" class="theme-choice">
                        <button class="theme-choice-pick" type="button" :aria-current="theme.id === themes.mode ? 'true' : null" @click="pick(theme.id)">
                            <span>{{ theme.name }}</span>
                        </button>
                        <button v-if="theme.id.startsWith('custom:')" type="button" class="theme-choice-delete" :aria-label="'Удалить тему ' + theme.name" @click="remove(theme.id)">
                            <material-icon name="DeleteOutlineOutlined" :size="19"></material-icon>
                        </button>
                    </li>
                </ul>
            </span>
        </span>
        <p v-if="error || themes.error" class="feedback" data-kind="error" role="alert">{{ error || themes.error }}</p>
    </div>`
};

