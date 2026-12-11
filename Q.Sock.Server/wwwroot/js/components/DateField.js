const dateLabel = new Intl.DateTimeFormat("ru", {dateStyle:"medium"});
const monthLabel = new Intl.DateTimeFormat("ru", {month:"long", year:"numeric"});

function localKey(date) {
    return [date.getFullYear(), date.getMonth() + 1, date.getDate()]
        .map(part => String(part).padStart(2,"0")).join("-");
}

export default {
    props: { label:String, modelValue:String },
    emits: ["update:modelValue"],
    setup(props, {emit}) {
        const open = Vue.ref(false), month = Vue.ref(new Date()), trigger = Vue.ref(null);
        const cells = Vue.computed(() => {
            const year = month.value.getFullYear(), index = month.value.getMonth();
            const offset = (new Date(year,index,1).getDay() + 6) % 7;
            return Array.from({length:42}, (_,i) => new Date(year,index,1+i-offset));
        });
        function toggle() {
            if (!open.value) month.value = props.modelValue ? new Date(props.modelValue + "T12:00:00") : new Date();
            open.value = !open.value;
        }
        function changeMonth(delta) {
            month.value = new Date(month.value.getFullYear(), month.value.getMonth()+delta, 1);
        }
        function dismiss() { open.value = false; trigger.value.focus(); }
        function choose(date) { emit("update:modelValue", date ? localKey(date) : ""); dismiss(); }
        return { open, month, cells, trigger, toggle, choose, dismiss, changeMonth, localKey, dateLabel, monthLabel, today:localKey(new Date()) };
    },
    template: `<div class="date-field" @focusout="$event.currentTarget.contains($event.relatedTarget) || (open = false)" @keydown.esc.stop.prevent="dismiss">
        <span>{{label}}</span>
        <button ref="trigger" class="input date-trigger" type="button" :aria-expanded="open" :aria-label="label + (modelValue ? ' ' + modelValue : '')" @click="toggle">
            <material-icon name="CalendarTodayOutlined" :size="18"></material-icon>
            {{modelValue ? dateLabel.format(new Date(modelValue + 'T12:00:00')) : 'Выберите дату'}}
            <material-icon name="ExpandMoreOutlined" :size="18"></material-icon>
        </button>
        <div v-if="open" class="date-calendar" role="group" :aria-label="label">
            <header><button type="button" aria-label="Предыдущий месяц" @click="changeMonth(-1)"><material-icon name="ChevronLeftOutlined" :size="20"></material-icon></button>
                <span aria-live="polite">{{monthLabel.format(month)}}</span>
                <button type="button" aria-label="Следующий месяц" @click="changeMonth(1)"><material-icon name="ChevronRightOutlined" :size="20"></material-icon></button></header>
            <div class="date-grid">
                <small v-for="name in ['Пн','Вт','Ср','Чт','Пт','Сб','Вс']" :key="name">{{name}}</small>
                <button v-for="day in cells" :key="localKey(day)" type="button" :aria-label="dateLabel.format(day)"
                    :aria-current="localKey(day) === today ? 'date' : null" :aria-pressed="localKey(day) === modelValue"
                    :class="{ 'date-other':day.getMonth() !== month.getMonth() }" @click="choose(day)">{{day.getDate()}}</button>
            </div>
            <footer><button type="button" class="btn" @click="choose(new Date())">Сегодня</button>
                <button v-if="modelValue" type="button" class="btn" @click="choose(null)">Сбросить</button></footer>
        </div>
    </div>`
};

