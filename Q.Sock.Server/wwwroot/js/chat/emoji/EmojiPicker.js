import { emojis, loadEmojis } from "./emojis.js";

export default {
    emits: ["pick"],
    setup() {
        void loadEmojis();
        const query = Vue.ref("");
        const category = Vue.ref("Smileys & Emotion");
        const groups = [
            ["Smileys & Emotion", "😀", "Лица"], ["People & Body", "👋", "Люди"],
            ["Animals & Nature", "🐱", "Животные"], ["Food & Drink", "🍕", "Еда"],
            ["Activities", "⚽", "Занятия"], ["Travel & Places", "🌍", "Места"],
            ["Objects", "💡", "Предметы"], ["Symbols", "❤️", "Символы"], ["Flags", "🏳️", "Флаги"]
        ];
        const items = Vue.computed(() => {
            const text = query.value.trim().toLowerCase().replace(/^:|:$/g, "");
            return emojis.value.filter(([, group, aliases]) =>
                text ? aliases.some(alias => alias.includes(text)) : group === category.value).slice(0, 300);
        });
        return { query, category, groups, items };
    },
    template: `<div class="chat-flyout emoji-flyout">
        <input-shell icon="SearchOutlined"><input v-model="query" class="input" placeholder="Поиск эмодзи" aria-label="Поиск эмодзи"></input-shell>
        <div class="emoji-tabs"><button v-for="[key, symbol, label] in groups" :key="key" type="button" class="chat-icon-btn"
            :class="{ 'chat-active': category === key }" :title="label" :aria-label="label" @click="category = key">{{ symbol }}</button></div>
        <div class="emoji-grid"><button v-for="[symbol, , aliases] in items" :key="symbol" type="button" class="chat-icon-btn"
            :title="':' + aliases[0] + ':'" @keydown.tab.exact.prevent.stop="$emit('pick',symbol)" @click="$emit('pick', symbol)">{{ symbol }}</button></div>
    </div>`
};
