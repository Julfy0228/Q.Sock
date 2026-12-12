
export const logoMark = "M 49,25 A 24,24 0 1 1 49,73 A 24,24 0 1 1 49,25 Z M 66,67 L 73,75";

export default {
    props: { size: { type: Number, default: 42 }, fullBleed: Boolean },
    template: `<svg :width="size" :height="size" viewBox="0 0 100 100" aria-hidden="true">
        <circle cx="50" cy="50" :r="fullBleed ? 50 : 47" fill="var(--logo-bg, #007ACC)"/>
        <path d="${logoMark}"
            fill="none" stroke="var(--logo-mark, #FFFFFF)" stroke-width="10.5" stroke-linecap="round"/>
    </svg>`
};

