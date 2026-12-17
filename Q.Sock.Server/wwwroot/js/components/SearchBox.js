export default {
    props: { action: Boolean },
    template: `<div class="search-box">
        <slot name="before"></slot><slot></slot>
        <button v-if="action" class="chat-icon-btn search-box-icon" type="submit" aria-label="Поиск сообщений">
            <material-icon name="SearchOutlined" :size="20" aria-hidden="true"></material-icon>
        </button>
        <material-icon v-else class="search-box-icon" name="SearchOutlined" :size="20" aria-hidden="true"></material-icon>
        <slot name="after"></slot>
    </div>`
};
