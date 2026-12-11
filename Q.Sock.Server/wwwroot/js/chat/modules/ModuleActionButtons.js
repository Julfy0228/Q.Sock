export default {
    props: { actions: Array, busy: Boolean },
    emits: ["run"],
    template: `<div v-if="actions?.length" class="module-actions">
        <button v-for="action in actions" :key="action.id" class="btn"
            :class="{ 'btn-primary': action.method !== 'GET' }" type="button" :disabled="busy"
            @click="$emit('run', action)">
            <material-icon :name="action.icon || (action.method === 'GET' ? 'OpenInNewOutlined' : 'DoneOutlined')" :size="18"></material-icon>
            {{ action.label }}
        </button>
    </div>`
};
