import Avatar from "../components/Avatar.js";
import IconButton from "../../components/IconButton.js";
import ParticipantMenu from "./ParticipantMenu.js";
import { compareRoles } from "./role-order.js";

export default {
    components: { Avatar, IconButton, ParticipantMenu },
    props: { members: Array, presence: Object, me: Object, space: Object, chat: Object, decorations: Object },
    emits: ["changed"],
    setup(props) {
        const menu = Vue.shallowRef(null);
        const participant = Vue.computed(() => props.members.find(person => person.userId === menu.value?.id));
        const actor = Vue.computed(() => props.members.find(person => person.userId === props.me.id));
        const groups = Vue.computed(() => {
            const grouped = new Map();
            const rest = [];
            for (const person of props.members) {
                const extra = props.decorations?.people?.get(person.userId);
                const roles = [...(person.roles ?? []), ...(extra?.roles ?? [])].sort(compareRoles);
                const section = roles.find(role => role.separateSection);
                const row = { ...person, name: person.displayName || person.userName,
                    color: roles.find(role => role.color)?.color, moduleCaption: extra?.captions.join(" · ") };
                if (!section) { rest.push(row); continue; }
                if (!grouped.has(section.id)) grouped.set(section.id, { role: section, members: [] });
                grouped.get(section.id).members.push(row);
            }
            return [...grouped.values()].sort((first, second) => compareRoles(first.role, second.role))
                .concat({ role: null, members: rest }).filter(group => group.members.length)
                .map(group => ({ ...group, members: group.members.sort((first, second) => first.name.localeCompare(second.name, "ru")) }));
        });

        function show(event, person, button) {
            const bounds = event.currentTarget.getBoundingClientRect();
            const trigger = button ? event.currentTarget : event.currentTarget.querySelector(".participant-menu-trigger");
            menu.value = {
                id: person.userId, trigger,
                point: { x: event.clientX || bounds.left, y: button ? bounds.bottom + 5 : event.clientY || bounds.bottom }
            };
        }

        function close(restoreFocus) {
            if (restoreFocus) menu.value?.trigger?.focus();
            menu.value = null;
        }
        Vue.watch(() => props.chat?.id, () => close(false));
        return { menu, participant, actor, groups, show, close };
    },
    template: `
      <div class="chat-inspector-body participant-panel">
        <p v-for="description in decorations?.descriptions || []" :key="description" class="text-muted module-member-description">{{ description }}</p>
        <section v-for="group in groups" :key="group.role?.id || 'others'" class="participant-group">
          <h3 v-if="group.role" class="participant-group-title">{{ group.role.name }} · {{ group.members.length }}</h3>
          <h3 v-else-if="groups.length > 1" class="participant-group-title">Участники · {{ group.members.length }}</h3>
          <div v-for="person in group.members" :key="person.userId" class="chat-person" @contextmenu.prevent="show($event, person, false)">
            <avatar :id="person.userId" :name="person.name" :version="person.avatarVersion" :presence="presence[person.userId]" :size="32"></avatar>
            <span><b :style="{color:person.color}">{{ person.name }}</b><small :title="person.customStatus || null">{{ person.customStatus || '@' + person.userName }}</small>
              <small v-if="person.moduleCaption">{{ person.moduleCaption }}</small></span>
            <icon-button class="participant-menu-trigger" icon="MoreVertOutlined" :label="'Действия для ' + person.name"
              :aria-expanded="menu?.id === person.userId" @click="menu?.id === person.userId ? close(true) : show($event, person, true)"></icon-button>
          </div>
        </section>
        <participant-menu v-if="menu && participant && chat" :key="participant.userId" :person="participant"
          :space="space" :chat="chat" :me="me" :actor="actor" :point="menu.point" @close="close" @changed="$emit('changed')"></participant-menu>
      </div>`
};
