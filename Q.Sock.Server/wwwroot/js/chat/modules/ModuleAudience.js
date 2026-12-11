import { isGuid, list } from "./module-contract.js";

export default {
    props: { groups: Array },
    emits: ["update"],
    setup(props, { emit }) {
        const selected = Vue.ref([]);
        const excluded = Vue.ref([]);
        const validGroups = Vue.computed(() => list(props.groups).filter(
            group => typeof group?.id === "string" && typeof group.title === "string" && Array.isArray(group.members)));
        const recipients = Vue.computed(() => {
            const people = validGroups.value.filter(group => selected.value.includes(group.id)).flatMap(group => group.members);
            return [...new Map(people.filter(person => isGuid(person?.userId) && typeof person.name === "string")
                .map(person => [person.userId, person])).values()].sort((first, second) => first.name.localeCompare(second.name, "ru"));
        });

        Vue.watch([selected, excluded, recipients], () => {
            const excludedUserIds = excluded.value.filter(id => recipients.value.some(person => person.userId === id));
            const count = recipients.value.length - excludedUserIds.length;
            emit("update", { groups: selected.value, excludedUserIds, valid: !selected.value.length || count > 0, count });
        }, { immediate: true });

        return { selected, excluded, validGroups, recipients };
    },
    template: `<div class="module-audience form">
        <fieldset v-if="validGroups.length" class="module-options">
            <legend>Группы и подгруппы</legend>
            <div class="call-recipient-list">
                <label v-for="group in validGroups" :key="group.id" class="checkbox-row">
                    <input type="checkbox" class="checkbox" :value="group.id" v-model="selected">{{ group.title }}
                </label>
            </div>
        </fieldset>
        <fieldset v-if="recipients.length" class="module-options">
            <legend>Исключить из вызова</legend>
            <div class="call-recipient-list">
                <label v-for="person in recipients" :key="person.userId" class="checkbox-row">
                    <input type="checkbox" class="checkbox" :value="person.userId" v-model="excluded">{{ person.name }}
                </label>
            </div>
        </fieldset>
        <p v-else-if="selected.length" class="text-muted">В выбранных группах нет доступных участников.</p>
    </div>`
};
