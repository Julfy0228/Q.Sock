import IconButton from "../../components/IconButton.js";

export default {
    components: { IconButton },
    props: { screens: Array, withLabels: Boolean, menu: Boolean },
    emits: ["open"],
    template: `
      <details v-if="menu && screens?.length" class="module-menu"
        @focusout="$event.currentTarget.contains($event.relatedTarget) || ($event.currentTarget.open = false)"
        @keydown.esc.stop="$event.currentTarget.open = false; $event.currentTarget.querySelector('summary').focus()">
        <summary class="chat-icon-btn" aria-label="Расширения" title="Расширения">
          <material-icon name="ExtensionOutlined" :size="21"></material-icon>
        </summary>
        <div class="module-menu-actions">
          <button v-for="screen in screens" :key="screen.key" class="btn" type="button"
            @click="$event.currentTarget.closest('details').open = false; $emit('open', screen)">
            <material-icon :name="screen.icon" :size="18"></material-icon>{{ screen.title }}
          </button>
        </div>
      </details>
      <template v-else-if="!menu">
        <template v-for="screen in screens" :key="screen.key">
          <button v-if="withLabels" class="btn" type="button" @click="$emit('open', screen)">
            <material-icon :name="screen.icon" :size="18"></material-icon>{{ screen.title }}
          </button>
          <icon-button v-else :icon="screen.icon" :label="screen.title" @click="$emit('open', screen)"></icon-button>
        </template>
      </template>`
};
