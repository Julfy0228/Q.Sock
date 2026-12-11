import { app } from "./app.js";
import { createThemePicker } from "./services/theme-picker.js";

app.config.globalProperties.$themes = createThemePicker();
void window.qsockThemes.ready.then(() => app.mount("#app"));