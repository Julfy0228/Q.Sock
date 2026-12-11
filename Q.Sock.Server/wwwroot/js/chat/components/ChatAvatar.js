import Avatar from "./Avatar.js";

export default {
    components: { Avatar },
    props: { chat: Object, size: Number, presence: Object, decorative: Boolean },
    setup(props) {
        const viewer = Vue.inject("chatViewer", null);
        const members = Vue.computed(() => {
            if (props.chat.type !== "group") return [];
            const people = props.chat.avatarMembers ?? [];
            const own = viewer?.value;
            return people.length === 1 && own ?
                [...people, { userId: own.id, name: own.displayName || own.userName, avatarVersion: own.avatarVersion }] : people;
        });
        return { members, memberSize: Vue.computed(() => Math.round(props.size * 0.62)) };
    },
    template: `<span v-if="members.length > 1" class="chat-group-avatar" aria-hidden="true"
        :style="{ '--group-avatar-size': size + 'px' }" :data-count="members.length">
        <avatar v-for="person in members" :key="person.userId" :id="person.userId" :name="person.name"
            :version="person.avatarVersion" :size="memberSize" decorative></avatar>
    </span>
    <avatar v-else :id="chat.directUserId || chat.id" :name="chat.name" :version="chat.avatarVersion"
        :kind="chat.directUserId ? 'user' : 'chat'" :size="size" :presence="presence" :decorative="decorative"></avatar>`
};
