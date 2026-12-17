import resizeTransition from "./directives/resize-transition.js";
import InputShell from "./components/InputShell.js";
import SearchBox from "./components/SearchBox.js";
import HelpButton from "./help/HelpButton.js";
import ThemeField from "./components/ThemeField.js";
import MaterialIcon from "./components/MaterialIcon.js";
import UserAvatar from "./components/UserAvatar.js";

import QSockLogo from "./components/QSockLogo.js";

export const app = Vue.createApp({});

app.directive("resize-transition", resizeTransition);
app.component("input-shell", InputShell);
app.component("search-box", SearchBox);
app.component("help-button", HelpButton);
app.component("theme-field", ThemeField);
app.component("material-icon", MaterialIcon);
app.component("qsock-logo", QSockLogo);
app.component("user-avatar", UserAvatar);
document.addEventListener("keydown", event => { if (event.key === "Tab" && !event.defaultPrevented) document.documentElement.classList.add("keyboard-input"); });
document.addEventListener("pointerdown", () => document.documentElement.classList.remove("keyboard-input"), true);
