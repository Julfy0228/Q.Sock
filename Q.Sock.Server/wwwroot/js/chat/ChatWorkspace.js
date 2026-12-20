import UiOutlet from "./modules/UiOutlet.js";
import AdminPanel from "../admin/AdminPanel.js";
import SpaceChannelList from "./layout/SpaceChannelList.js";
import ChatListItem from "./layout/ChatListItem.js";
import DateField from "../components/DateField.js";
import EmojiField from "./emoji/EmojiField.js";
import SpaceSettings from "./settings/SpaceSettings.js";
import ParticipantPanel from "./settings/ParticipantPanel.js";
import ProfilePanel from "./settings/ProfilePanel.js";
import TextField from "../components/TextField.js";
import SelectField from "../components/SelectField.js";
import PanelDivider from "./layout/PanelDivider.js";
import { setBrowserIcon } from "../services/browser-icon.js";
import MessageContent from "./thread/MessageContent.js";
import { api, forwardMessages, loadScript, shortDate, timeLabel, token } from "./chat-api.js";
import Avatar from "./components/Avatar.js";
import ChatAvatar from "./components/ChatAvatar.js";
import CallRecipients from "./call/CallRecipients.js";
import IncomingCallDialog from "./call/IncomingCallDialog.js";
import IconButton from "../components/IconButton.js";
import MessageText from "./thread/MessageText.js";
import ChatThread from "./thread/ChatThread.js";
import CallStage from "./call/CallStage.js";
import AudioControls from "./call/AudioControls.js";
import CallConnection from "./call/CallConnection.js";
import { useCall } from "./call/useCall.js";
import { useNotificationSounds } from "./useNotificationSounds.js";
import NotificationSettings, { messageNotification } from "./settings/NotificationSettings.js";
import ModuleOpenButtons from "./modules/ModuleOpenButtons.js";
import ModuleControl from "./modules/ModuleControl.js";
import { useLibrary } from "./media/useLibrary.js";
import MediaPanel from "./media/MediaPanel.js";
import MediaNav from "./media/MediaNav.js";
import MediaDialog from "./media/MediaDialog.js";
import UiTree from "./modules/UiTree.js";
import ModuleScreen from "./modules/ModuleScreen.js";
import { memberDecorations, useModuleUi } from "./modules/useModuleUi.js";

const mobileTabs = [
    { page: "chats", title: "Чаты" },
    { page: "spaces", icon: "GroupsOutlined", title: "Пространства" },
    { page: "calls", icon: "CallOutlined", title: "Звонки" },
    { page: "profile", icon: "PersonOutlineOutlined", title: "Профиль" }
];
const adminSections = [
    { id: "overview", label: "Обзор", title: "Обзор сервера", icon: "DashboardOutlined" },
    { id: "users", label: "Пользователи", icon: "PeopleOutlineOutlined" },
    { id: "chats", label: "Чаты", icon: "ChatBubbleOutlineOutlined" },
    { id: "invites", label: "Приглашения", icon: "PersonAddOutlined" },
    { id: "spaces", label: "Пространства", icon: "GroupsOutlined" },
    { id: "calls", label: "Звонки", icon: "CallOutlined" },
    { id: "storage", label: "Хранилище", icon: "StorageOutlined" },
    { id: "plugins", label: "Плагины", icon: "ExtensionOutlined" },
    { id: "audit", label: "Журнал действий", icon: "HistoryOutlined" },
    { id: "settings", label: "Настройки", icon: "SettingsOutlined" },
    { id: "backup", label: "Резервные копии", icon: "BackupOutlined" }
];
const nameOf = user => user?.displayName || user?.name || user?.userName || "";
const chatIcon = chat => ({ channel: "TagOutlined", room: "VolumeUpOutlined", group: "GroupOutlined", direct: "PersonOutlineOutlined" })[chat?.type];

export default {
    components: { UiOutlet, MediaPanel, MediaNav, MediaDialog, UiTree, NotificationSettings, AdminPanel, ChatAvatar, CallRecipients, IncomingCallDialog, AudioControls, CallConnection, SpaceChannelList, ChatListItem, DateField, EmojiField, SpaceSettings, ParticipantPanel, ProfilePanel, TextField, SelectField, PanelDivider, MessageContent, Avatar, IconButton, MessageText, ChatThread, CallStage, ModuleOpenButtons, ModuleScreen, ModuleControl },
    setup() {
        const me = Vue.ref(null);
        const profileId = Vue.ref(null);
        const mobileBreakpoint = window.matchMedia("(max-width: 740px)");
        const mobileLayout = Vue.ref(mobileBreakpoint.matches);
        const mobileProfilePage = Vue.ref("");
        async function logout() {
            try {
                const response = await fetch("/api/auth/web/logout", {method:"POST", headers:{"X-QSock-Browser-Session":"session"}});
                if (!response.ok) throw new Error("Не удалось выйти.");
                location.replace("/login");
            } catch (e) { dialog.value = ""; error.value = e.message; }
        }
        const settingsPage = Vue.ref("");
        function openAdmin() {
            if (!me.value?.isAdmin || sidebarPage.value === "admin") return;
            spaceId.value = null;
            selection.value = null;
            right.value = "";
            dialog.value = "";
            mobileChat.value = false;
            adminSection.value = adminSections[0];
            sidebarPage.value = "admin";
            leftCollapsed.value = false;
            if (media.active) media.minimized = true;
            history.replaceState(null, "", "/admin");
        }

        function selectAdminSection(section) {
            adminSection.value = section;
            if (mobileLayout.value) mobileChat.value = true;
        }

        let helpReturn;
        function openHelp() {
            helpReturn = { page: sidebarPage.value, inChat: mobileChat.value };
            dialog.value = "";
            sidebarPage.value = "help";
            right.value = "";
            if (media.active) media.minimized = true;
        }

        function closeHelp() {
            sidebarPage.value = helpReturn?.page ?? "chats";
            mobileChat.value = helpReturn?.inChat ?? false;
        }

        function openCalls() {
            if (sidebarPage.value === "admin") home();
            sidebarPage.value = "calls";
            mobileChat.value = false;
            scheduleRefresh();
        }
        function openProfile(id) {
            if (mobileLayout.value && id === me.value?.id) {
                openMobileTab("profile");
                return;
            }
            settingsPage.value = "";
            profileId.value = id;
            dialog.value = "profile";
        }
        Vue.provide("openProfile", openProfile);
        Vue.provide("chatViewer", me);
        function openSharedChat(id) { dialog.value = ""; pick(chats.value.find(chat => chat.id === id)); }
        const sections = Vue.ref([]);
        const channelList = Vue.ref(null);
        const deleteTarget = Vue.shallowRef(null);
        async function loadSections(id) {
            if (!id) { sections.value = []; return; }
            try { const data = await api("spaces/" + id + "/sections"); if (spaceId.value === id) sections.value = data; }
            catch (e) { error.value = e.message; }
        }
        async function refreshChannels() {
            await Promise.all([loadSections(spaceId.value), refresh()]);
        }

        function confirmDelete(type, target) {
            openDialog(type);
            deleteTarget.value = target;
        }

        function openChannel(chat) {
            if (chat.type === "room") void startCall(chat);
            else pick(chat);
        }
        const chats = Vue.ref([]);
        const spaces = Vue.ref([]);
        const startsInAdmin = /^\/admin\/?$/i.test(location.pathname);
        const selection = Vue.ref(startsInAdmin ? null : new URLSearchParams(location.search).get("id"));
        const spaceId = Vue.ref(null);
        const sidebarPage = Vue.ref(startsInAdmin ? "admin" : "chats");
        const adminSection = Vue.ref(adminSections[0]);
        const mobileChat = Vue.ref(!!selection.value);
        const listSearch = Vue.ref(false);
        const listQuery = Vue.ref("");
        const listInput = Vue.ref(null);
        const right = Vue.ref("");
        const leftCollapsed = Vue.ref(false);
        const callChatCollapsed = Vue.ref(false);
        const leftPanelHide = Vue.ref(null);
        const leftPanelShow = Vue.ref(null);

        function toggleLeftPanel() {
            leftCollapsed.value = !leftCollapsed.value;
            const button = leftCollapsed.value ? leftPanelShow : leftPanelHide;
            void Vue.nextTick(() => button.value?.$el.focus({ preventScroll: true }));
        }
        const pinsScreen = Vue.ref(null);
        const pinsTrigger = Vue.ref(null);
        const error = Vue.ref("");
        const liveEvent = Vue.shallowRef(null);
        const connection = Vue.shallowRef(null);
        const presence = Vue.reactive({});
        const typists = Vue.reactive({});
        const callProfiles = Vue.reactive({});
        const roomPresence = Vue.ref({});
        const calls = Vue.ref([]);
        const incoming = Vue.ref(null);
        const members = Vue.ref([]);
        const dialog = Vue.ref("");
        const dialogRoot = Vue.ref(null);
        Vue.watch(dialog, mode => {
            if (mode && !dialogRoot.value?.contains(document.activeElement))
                dialogRoot.value?.focus({ preventScroll: true });
        }, { flush: "post" });
        const draft = Vue.reactive({ type: "direct", name: "", description: "", category: "", icon: "", discussionChannelId: "", users: [] });
        const userQuery = Vue.ref("");
        const people = Vue.ref([]);
        const dialogError = Vue.ref("");
        const saving = Vue.ref(false);
        const forwarded = Vue.ref(null);
        const pins = Vue.ref([]);
        const jumpTo = Vue.ref(null);
        const hoverSpace = Vue.ref(null);
        const filterOpen = Vue.ref(false);
        const filterDialog = Vue.ref(null);
        Vue.watch(filterOpen, open => {
            if (open && !filterDialog.value?.open) filterDialog.value?.showModal();
            else if (!open && filterDialog.value?.open) filterDialog.value.close();
        }, { flush: "post" });
        const search = Vue.reactive({ text: "", author: "", has: "", mention: "", after: "", before: "", scope: "chat", oldest: false });
        const filterDraft = Vue.reactive({});
        function openFilters() {
            if (right.value !== "search") togglePanel("search");
            const { text, ...fields } = search;
            Object.assign(filterDraft, fields);
            filterOpen.value = true;
        }
        function applyFilters() {
            Object.assign(search, filterDraft);
            filterOpen.value = false;
            void doSearch();
        }
        const results = Vue.ref([]);
        const searched = Vue.ref(false);
        const searching = Vue.ref(false);
        const searchMore = Vue.ref(false);
        const sounds = useNotificationSounds();
        const media = Vue.reactive(useCall(error, () => sounds.play("call_out")));
        Vue.watch(() => incoming.value?.id ?? null, sounds.setIncomingCall);
        Vue.watch(() => media.active, (current, previous) => {
            if (current) void sounds.play("call_in");
            else if (previous) {
                void sounds.play("call_out");
                const room = previous.chat;
                if (!media.connecting && room.type === "room" && selected.value?.id === room.id) {
                    const discussion = chats.value.find(chat => chat.id === room.discussionChannelId);
                    if (discussion) pick(discussion);
                }
            }
        });
        let snapshotTimer, typingTimer, refreshTimer;
        let disposed = false;
        let snapshotRevision = 0;
        let searchRevision = 0;
        let selectionForSearch = selection.value;

        const activeMobileTab = Vue.computed(() => sidebarPage.value === "chats" && spaceId.value
            ? "spaces" : sidebarPage.value);
        const filteredSpaces = Vue.computed(() => {
            const query = listQuery.value.toLowerCase();
            return spaces.value.filter(item => item.name.toLowerCase().includes(query));
        });
        const pinsOnPhone = Vue.computed(() => mobileLayout.value && right.value === "pins");
        Vue.watch(pinsOnPhone, visible => {
            if (visible) void Vue.nextTick(() => pinsScreen.value?.querySelector("button")?.focus({ preventScroll: true }));
        });
        function closeMobilePins() {
            right.value = "";
            void Vue.nextTick(() => pinsTrigger.value?.$el?.focus({ preventScroll: true }));
        }

        const selected = Vue.computed(() => chats.value.find(chat => chat.id === selection.value));
        const space = Vue.computed(() => spaces.value.find(item => item.id === spaceId.value));
        const tabName = Vue.computed(() => {
            if (sidebarPage.value === "media") return [library.state.entry.title,library.title].join("/");
            if (sidebarPage.value === "admin") return "Администрирование/"+(adminSection.value.title||adminSection.value.label);
            if (sidebarPage.value === "calls") return "Звонки";
            if (sidebarPage.value === "profile") return "Профиль";
            if (sidebarPage.value === "help") return "Справка";
            if (space.value) return [space.value.name, selected.value?.name].filter(Boolean).join("/");
            return [sidebarPage.value === "spaces" ? "Пространства" : "Чаты", selected.value?.name].filter(Boolean).join("/");
        });
        Vue.watch(tabName, name => { document.title = name; }, { immediate: true });
        const unreadBySpace = Vue.computed(() => {
            const totals = new Map();
            for (const chat of chats.value)
                totals.set(chat.spaceId ?? null, (totals.get(chat.spaceId ?? null) || 0) + (chat.unreadCount || 0));
            return totals;
        });
        const unreadFor = id => unreadBySpace.value.get(id ?? null) || 0;
        Vue.watch(() => Array.from(unreadBySpace.value.values()).reduce((sum, count) => sum + count, 0),
            setBrowserIcon, { immediate: true });
        const moduleContext = Vue.computed(() => ({ spaceId: spaceId.value, chatId: selected.value?.id }));
        const moduleUi = useModuleUi(moduleContext);
        const library = useLibrary(me);
        const sharedList = new URLSearchParams(location.search).get("playlist");
        const mediaEntries = Vue.computed(()=>moduleUi.at("sidebar").filter(e=>e.ui?.style==="workspace"));
        function showLibrary(entry=library.state.entry,list=null) {
            if (!entry) return;
            listSearch.value=false;
            if (library.state.entry?.key!==entry.key || list || !library.state.sources) void library.open(entry,list||"library");
            selection.value=null;
            spaceId.value=null;
            right.value="";
            leftCollapsed.value=false;
            mobileChat.value=true;
            sidebarPage.value="media";
            if(media.active) media.minimized=true;
            history.replaceState(null,"","/chats");
        }
        if (/^[a-f0-9]{32}$/.test(sharedList)) {
            const stop=Vue.watch(mediaEntries, entries=>{
                const entry=entries.find(e=>e.regions?.navigation?.type==="Collections");
                if(entry){ stop(); showLibrary(entry,sharedList); }
            });
        }
        Vue.provide("moduleHost",{
            regions:moduleUi.regions,library,
            open:(entry,extra)=>openModule(entry,{...moduleContext.value,...extra})
        });
        Vue.provide("mediaLibrary", {library,mediaEntries});
        const moduleScreen = Vue.shallowRef(null);
        const moduleTitle = Vue.ref("");
        const moduleBusy = Vue.ref(false);
        const decorations = Vue.shallowRef(null);
        const decorationsRevision = Vue.ref(0);
        const decorationScreens = Vue.computed(() => moduleUi.at("participants"));
        Vue.watch(() => [right.value, moduleContext.value, decorationScreens.value, decorationsRevision.value],
            async ([panel, context, screens], _, onCleanup) => {
                decorations.value = null;
                if (panel !== "people" || !screens.length) return;
                const controller = new AbortController();
                onCleanup(() => controller.abort());
                const result = await memberDecorations(screens, context, controller.signal);
                if (!controller.signal.aborted) decorations.value = result;
            });

        function openModule(entry, context = moduleContext.value, camera = false) {
            if (entry.ui?.style==="workspace") return showLibrary(entry);
            moduleScreen.value = { entry, context, camera, returnTo: dialog.value };
            moduleTitle.value = entry.title;
            openDialog("module");
        }

        function closeDialog() {
            if (saving.value || moduleBusy.value) return;
            dialog.value = dialog.value === "module" ? moduleScreen.value?.returnTo || "" : "";
        }

        function escapeDialog(event) {
            if (event.key !== "Escape" || event.defaultPrevented || !dialog.value || document.querySelector("dialog:modal")) return;
            event.preventDefault();
            closeDialog();
        }

        function updatedModule() {
            decorationsRevision.value++;
            scheduleRefresh();
        }

        async function navigateModule({ type, id }) {
            try {
                const call = type === "call" ? await api("calls/" + id) : null;
                const chatId = call?.chatId || id;
                if (!chats.value.some(chat => chat.id === chatId)) await refresh();
                const chat = chats.value.find(chat => chat.id === chatId);
                if (!chat) throw new Error("Беседа недоступна.");
                if (type === "chat") pick(chat);
                else await join(chat, call, moduleScreen.value?.camera);
                dialog.value = "";
            } catch (failure) { error.value = failure.message; }
        }

        const thread = Vue.computed(() => selected.value?.type === "room"
            ? chats.value.find(chat => chat.id === selected.value.discussionChannelId)
            : selected.value);
        const showCall = Vue.computed(() => !!media.active && !media.minimized && media.active.chat.id === selected.value?.id);
        const callChatHidden = Vue.computed(() => showCall.value && (!!right.value || !mobileLayout.value && callChatCollapsed.value));

        function toggleCallChat() {
            if (right.value) {
                right.value = "";
                callChatCollapsed.value = false;
                return;
            }
            callChatCollapsed.value = !callChatCollapsed.value;
        }

        const sidebarChats = Vue.computed(() => chats.value
            .filter(chat => spaceId.value ? chat.spaceId === spaceId.value : !chat.spaceId)
            .filter(chat => !listQuery.value || [chat.name, chat.description].some(text => text?.toLowerCase().includes(listQuery.value.toLowerCase()))));
        Vue.watch(spaceId, loadSections);
        const channelGroups = Vue.computed(() => {
            const groups = new Map([["", []], ...sections.value.map(title => [title, []])]);
            for (const chat of sidebarChats.value) {
                const title = chat.category || "";
                if (!groups.has(title)) groups.set(title, []);
                groups.get(title).push(chat);
            }
            for (const channels of groups.values()) channels.sort((a,b) => a.channelPosition - b.channelPosition || a.name.localeCompare(b.name));
            return [...groups];
        });
        function participantsIn(id) {
            if (media.active?.chat.id !== id) return roomPresence.value[id] ?? [];
            return media.people.map(person => ({
                userId:person.userId, name:callProfiles[person.userId]?.name || person.name,
                avatarVersion:callProfiles[person.userId]?.avatarVersion, muted:person.muted,
                deafened:person.deaf, microphoneLocked:person.microphoneLocked, soundLocked:person.soundLocked,
                camera:!!person.camera.attach, sharing:!!person.screen.attach
            }));
        }
        const activeCalls = Vue.computed(() => {
            const current = media.active;
            const live = calls.value.filter(call => call.status === "live");
            if (current && !live.some(call => call.id === current.call.id))
                live.unshift(current.call);
            return live.map(call => ({
                ...call,
                chat: current?.call.id === call.id ? current.chat : chats.value.find(c => c.id === call.chatId),
                connected: current?.call.id === call.id
            })).filter(call => call.chat);
        });
        const threadTypists = Vue.computed(() => Object.values(typists).filter(t => t.chatId === thread.value?.id).map(t => t.name));

        function pick(chat, preservePanel = false) {
            if (!chat) return;
            if (media.active && media.active.chat.id !== chat.id) media.minimized = true;
            selection.value = chat.id;
            spaceId.value = chat.spaceId ?? null;
            sidebarPage.value = "chats";
            mobileChat.value = true;
            if (selectionForSearch !== chat.id) {
                selectionForSearch = chat.id; searchRevision++; results.value = []; searched.value = false; searching.value = false;
                searchMore.value = false; searchCursor = null; filterOpen.value = false;
                Object.assign(search, {text:"", author:"", has:"", mention:"", after:"", before:"", scope:"chat", oldest:false});
            }
            if (!preservePanel) {
                right.value = "";
                jumpTo.value = null;
            }
            history.replaceState(null, "", "/chats?id=" + chat.id);
        }

        function home() {
            spaceId.value = null;
            sidebarPage.value = "chats";
            selection.value = null;
            right.value = "";
            mobileChat.value = false;
            if (media.active) media.minimized = true;
            history.replaceState(null, "", "/chats");
        }

        function openMobileTab(page) {
            if (activeMobileTab.value === page && !mobileChat.value &&
                (page !== "spaces" || !spaceId.value)) return;
            home();
            sidebarPage.value = page;
            listSearch.value = false;
            listQuery.value = "";
            mobileProfilePage.value = "";
            if (page === "calls") scheduleRefresh();
        }

        function layoutChanged(event) {
            mobileLayout.value = event.matches;
            if (!event.matches && ["spaces", "profile"].includes(sidebarPage.value)) home();
            if (event.matches && dialog.value === "profile" && profileId.value === me.value?.id) {
                dialog.value = "";
                openMobileTab("profile");
                mobileProfilePage.value = settingsPage.value;
            }
        }

        function pickSpace(item) {
            home();
            if (mobileLayout.value) {
                listSearch.value = false;
                listQuery.value = "";
            }
            spaceId.value = item.id;
            hoverSpace.value = null;
        }

        async function refresh() {
            const request = ++snapshotRevision;
            const pendingCall = incoming.value?.id;
            try {
                const values = await Promise.all([api("chats"), api("spaces"), api("calls"), api("calls/rooms/presence")]);
                if (disposed || request !== snapshotRevision) return;
                [chats.value, spaces.value, calls.value, roomPresence.value] = values;
                if (pendingCall && incoming.value?.id === pendingCall && !calls.value.some(call => call.id === pendingCall))
                    incoming.value = null;
                if (spaceId.value && !spaces.value.some(item => item.id === spaceId.value)) home();
                if (dialog.value === "spaceSettings" && !space.value?.canManage) dialog.value = "";
                if (spaceId.value) void loadSections(spaceId.value);
                if (selection.value && !selected.value) home();
                if (selected.value) spaceId.value = selected.value.spaceId ?? null;
                for (const items of Object.values(roomPresence.value))
                    for (const person of items) callProfiles[person.userId] = person;
                const ids = [...new Set([me.value.id, ...chats.value.flatMap(chat => [chat.directUserId, ...chat.avatarMembers.map(member => member.userId)])].filter(Boolean))].slice(0, 100);
                const states = await api("presence", { method: "POST", data: ids });
                if (request === snapshotRevision)
                    for (const state of states) presence[state.userId] = state;
            } catch (failure) { if (!disposed) error.value = failure.message; }
        }

        function scheduleRefresh() {
            if (refreshTimer) return;
            refreshTimer = setTimeout(() => { refreshTimer = null; void refresh(); }, 180);
        }

        async function setup() {
            try {
                me.value = await api("me");
                void moduleUi.load();
                if (new URLSearchParams(location.search).get("profile") === "me") openProfile(me.value.id);
                await refresh();
                const signalr = await loadScript("signalr.min.js", "signalR");
                if (disposed) return;
                const client = new signalr.HubConnectionBuilder().withUrl("/chat", { accessTokenFactory: token })
                    .withAutomaticReconnect().build();
                connection.value = client;
                client.on("Changed", event => {
                    const message = event.kind === "message" && event.value?.message;
                    if (message && message.senderId !== me.value.id) {
                        const readingChat = event.chatId === thread.value?.id && mobileChat.value &&
                            !(showCall.value && right.value) && document.visibilityState === "visible" && document.hasFocus();
                        if (!readingChat && messageNotification(me.value.id, event.value.spaceId, event.chatId, event.mention))
                            void sounds.play("message");
                    }
                    liveEvent.value = { ...event, connection: client };
                    scheduleRefresh();
                    if (right.value === "pins" && event.chatId === thread.value?.id &&
                        (event.value?.pinnedIds || event.value?.deletedIds)) void loadPins();
                    if (event.kind === "custom-status" && event.userId === me.value.id)
                        void api("me").then(user => { if (!disposed) me.value = user; }).catch(() => {});
                    if (event.kind === "call" && media.active) void checkCall();
                    if (event.kind === "chat-deleted" && media.active?.chat.id === event.chatId) void media.leave();
                });
                client.on("IncomingCall", call => {
                    if (!media.active) incoming.value = call;
                    scheduleRefresh();
                });
                client.on("IncomingCallAnswered", id => {
                    if (incoming.value?.id === id) incoming.value = null;
                });
                client.on("CallEnded", ({ callId }) => {
                    if (incoming.value?.id === callId) incoming.value = null;
                    if (media.active?.call.id === callId) void media.leave();
                });
                client.on("PresenceChanged", event => {
                    presence[event.userId] = { ...event, lastSeenUtc: event.changedAtUtc };
                });
                client.on("ChatTyping", event => {
                    const person = members.value.find(item => item.userId === event.userId);
                    typists[event.userId] = { ...event, name: nameOf(person) || selected.value?.name || "Участник" };
                });
                client.on("SessionRevoked", () => location.replace("/login"));
                client.onreconnected(() => {
                    liveEvent.value = { kind: "message", chatId: thread.value?.id, connection: client };
                    scheduleRefresh();
                });
                liveEvent.value = { connection: client };
                client.onreconnecting(() => { presence[me.value.id] = { isOnline: false }; });
                await client.start();
                presence[me.value.id] = { userId: me.value.id, isOnline: true };
                scheduleRefresh();
            } catch (failure) { if (!disposed) error.value = failure.message; }
        }

        async function checkCall() {
            const current = media.active;
            if (!current) return;
            const data = await api("calls/" + current.call.id).catch(() => null);
            if (data?.status === "ended" && current === media.active) await media.leave();
        }

        Vue.onMounted(() => {
            mobileBreakpoint.addEventListener("change", layoutChanged);
            document.addEventListener("keydown", escapeDialog);
            void setup();
            snapshotTimer = setInterval(() => { if (me.value && document.visibilityState === "visible") void refresh(); }, 20000);
            typingTimer = setInterval(() => {
                for (const [id, event] of Object.entries(typists))
                    if (new Date(event.expiresAtUtc).getTime() <= Date.now()) delete typists[id];
            }, 500);
        });
        Vue.onUnmounted(() => {
            mobileBreakpoint.removeEventListener("change", layoutChanged);
            document.removeEventListener("keydown", escapeDialog);
            disposed = true;
            clearInterval(snapshotTimer); clearInterval(typingTimer); clearTimeout(refreshTimer);
            void connection.value?.stop();
            void media.leave();
        });
        let membersRevision = 0;
        async function loadMembers(id) {
            const revision = ++membersRevision;
            if (!id) return;
            try {
                const rows = await api("chats/" + id + "/members");
                if (revision === membersRevision && selected.value?.id === id) {
                    members.value = rows;
                    for (const person of rows) callProfiles[person.userId] = { ...person, name: nameOf(person) };
                }
            } catch { }
        }
        function refreshParticipants() { return loadMembers(selected.value?.id); }
        Vue.watch(() => selected.value?.id, id => {
            members.value = [];
            void loadMembers(id);
        });
        Vue.watch(liveEvent, event => {
            const chat = selected.value;
            if (!chat) return;
            if (event?.chatId === chat.id && ["members", "permissions", "roles"].includes(event.kind) ||
                event?.kind === "space-roles" && event.spaceId === chat.spaceId ||
                event?.kind === "custom-status" && members.value.some(member => member.userId === event.userId))
                void refreshParticipants();
        });
        Vue.watch(() => [media.active?.chat.id, media.people.map(person => person.userId).join(",")], async ([chatId], _, cleanup) => {
            if (!chatId) return;
            const controller = new AbortController();
            cleanup(() => controller.abort());
            try {
                const rows = await api("chats/" + chatId + "/members", { signal: controller.signal });
                if (controller.signal.aborted || media.active?.chat.id !== chatId) return;
                for (const person of rows)
                    callProfiles[person.userId] = { ...person, name: nameOf(person) };
            } catch { }
        });

        function openListSearch() {
            listSearch.value = !listSearch.value;
            listQuery.value = "";
            void Vue.nextTick(() => listInput.value?.focus());
        }

        async function newChat(type = "direct", prefill = false) {
            openDialog("new", type);
            if (!prefill || !selected.value) return;
            const current = selected.value;
            const rows = await api("chats/" + current.id + "/members").catch(() => []);
            if (dialog.value !== "new" || draft.type !== type) return;
            draft.users = rows.filter(user => user.userId !== me.value.id).map(user => ({ ...user, id: user.userId }));
        }

        function openDialog(mode, type = "channel") {
            dialog.value = mode;
            dialogError.value = "";
            userQuery.value = "";
            people.value = [];
            const current = mode === "details" ? selected.value : null;
            Object.assign(draft, { type, name: current?.name ?? "", description: current?.description ?? "",
                category: current?.category ?? "", icon: current?.icon ?? "", discussionChannelId: current?.discussionChannelId ?? "", users: [] });
        }

        Vue.watch(userQuery, (query, _, cleanup) => {
            let current = true;
            const timer = setTimeout(async () => {
                try {
                    const results = query.trim() ? await api("users?search=" + encodeURIComponent(query.trim())) : [];
                    if (current) people.value = results.filter(user => user.id !== me.value.id);
                } catch (failure) { if (current) dialogError.value = failure.message; }
            }, 200);
            cleanup(() => { current = false; clearTimeout(timer); });
        });

        function choose(user) {
            if (draft.type === "direct") { draft.users = [user]; void saveDialog(); return; }
            const index = draft.users.findIndex(item => item.id === user.id);
            if (index >= 0) draft.users.splice(index, 1);
            else draft.users.push(user);
        }

        async function saveDialog() {
            if (saving.value) return;
            saving.value = true;
            dialogError.value = "";
            try {
                const mode = dialog.value;
                const data = { ...draft, userIds: draft.users.map(user => user.id),
                    discussionChannelId: draft.discussionChannelId || null };
                if (mode === "sectionDelete") {
                    await api("spaces/" + spaceId.value + "/sections", {
                        method: "POST", data: { operation:"delete", name:deleteTarget.value }
                    });
                    await refreshChannels();
                } else if (mode === "channelDelete" || mode === "chatDelete") {
                    const target = deleteTarget.value;
                    await api("chats/" + target.id, { method: "DELETE" });
                    if (media.active?.chat.id === target.id) await media.leave();
                    if (selected.value?.id === target.id) {
                        selection.value = null;
                        right.value = "";
                        mobileChat.value = false;
                        history.replaceState(null, "", "/chats");
                    }
                    await refresh();
                } else if (mode === "space") {
                    const item = await api("spaces", { method: "POST", data: { name: draft.name } });
                    await refresh();
                    pickSpace(spaces.value.find(space => space.id === item.id) ?? item);
                } else if (mode === "details") {
                    const id = selected.value.id;
                    if (draft.name !== selected.value.name)
                        await api("chats/" + id, { method: "PATCH", data: { name: draft.name } });
                    await api("chats/" + id + "/details", { method: "PATCH", data });
                    if (selected.value.type === "room" && data.discussionChannelId !== selected.value.discussionChannelId)
                        await api("chats/" + id + "/discussion", { method: "PUT", data: { discussionChannelId: data.discussionChannelId } });
                    await refresh();
                } else {
                    const result = await api("chats", { method: "POST", data: { ...data, spaceId: mode === "channel" ? spaceId.value : null } });
                    await refresh();
                    pick(chats.value.find(chat => chat.id === result.id));
                }
                dialog.value = "";
            } catch (failure) { dialogError.value = failure.message; }
            finally { saving.value = false; }
        }

        async function spaceDeleted(id) {
            if (["spaceSettings", "spaceNotifications"].includes(dialog.value)) dialog.value = "";
            if (media.active?.chat.spaceId === id) await media.leave();
            if (spaceId.value === id) home();
            await refresh();
        }

        const callDraft = Vue.shallowRef(null);
        let audiencePending = false;
        const incomingChat = Vue.computed(()=>chats.value.find(chat=>chat.id===incoming.value?.chatId));
        async function declineIncoming() {
            const call=incoming.value, chat=incomingChat.value;
            incoming.value=null;
            if(call&&chat?.type==="direct"){
                try{await api("calls/"+call.id+"/end",{method:"POST"});}
                catch(failure){error.value=failure.message;}
                scheduleRefresh();
            }
        }

        async function startCall(chat, camera = false) {
            if (audiencePending) return;
            const activeCall = calls.value.find(item => item.chatId === chat.id && item.status === "live");
            if (chat.type === "room" && !activeCall && media.active?.chat.id !== chat.id) {
                const context = { spaceId: chat.spaceId, chatId: chat.id };
                const current = { ...moduleContext.value };
                audiencePending = true;
                try {
                    const entry = await moduleUi.callAudience(context);
                    if (disposed || current.chatId !== moduleContext.value.chatId || current.spaceId !== moduleContext.value.spaceId)
                        return;
                    if (entry) {
                        openModule(entry, context, camera);
                        return;
                    }
                } finally { audiencePending = false; }
            }
            if (chat.type === "group" && !activeCall && media.active?.chat.id !== chat.id) {
                callDraft.value = { chat, camera };
                openDialog("callRecipients");
            } else void join(chat, activeCall, camera);
        }

        function placeGroupCall(recipients) {
            const { chat, camera } = callDraft.value;
            dialog.value = "";
            callDraft.value = null;
            void join(chat, null, camera, recipients);
        }

        async function join(chat, call, camera = false, recipients) {
            if (!chat || media.connecting) return;
            if (chat.type === 'room' && selected.value?.type !== 'room') returnChat = selected.value;
            const fromCalls = mobileLayout.value && sidebarPage.value === "calls";
            incoming.value = null;
            await media.join(chat, call ?? calls.value.find(item => item.chatId === chat.id && item.status === "live"), camera, recipients);
            if (media.active?.chat.id === chat.id) {
                pick(chat);
                if (fromCalls) sidebarPage.value = "calls";
                right.value = "";
                media.minimized = false;
            }
            scheduleRefresh();
        }

        let returnChat = null;
        function minimizeCall() {
            media.minimized=true;
            if (selected.value?.type !== "room") return;
            if (returnChat) pick(returnChat);
            else { selection.value=null; mobileChat.value=false; history.replaceState(null,"","/chats"); }
        }
        function resumeCall() {
            if (!media.active) return;
            if (selected.value?.type !== "room") returnChat=selected.value;
            pick(media.active.chat);
            right.value = "";
            media.minimized = false;
        }

        let pinRequest;
        let pinOffset = 0;
        const pinsMore = Vue.ref(false);
        const pinsLoading = Vue.ref(false);

        async function loadPins(append = false) {
            const id = thread.value?.id;
            if (!id || append && (!pinsMore.value || pinsLoading.value)) return;
            pinRequest?.abort();
            const controller = new AbortController();
            pinRequest = controller;
            pinsLoading.value = true;
            if (!append) { pinOffset = 0; pins.value = []; }
            try {
                const page = await api("chats/" + id + "/pins/page?offset=" + pinOffset, { signal: controller.signal });
                if (controller.signal.aborted || id !== thread.value?.id) return;
                const present = new Set(pins.value.map(item => item.id));
                pins.value = append ? [...pins.value, ...page.items.filter(item => !present.has(item.id))] : page.items;
                pinOffset += page.items.length;
                pinsMore.value = !!page.next;
            } catch (failure) { if (!controller.signal.aborted) error.value = failure.message; }
            finally { if (pinRequest === controller) pinsLoading.value = false; }
        }

        function togglePanel(panel) {
            right.value = right.value === panel ? "" : panel;
            if (right.value === "pins") void loadPins();
            if (right.value === "search") {
                search.scope = thread.value ? "chat" : "space";
                filterOpen.value = false;
            }
        }

        function commitSearch() {
            const aliases={от:"author",from:"author",упоминание:"mention",mentions:"mention",до:"before",before:"before",после:"after",after:"after",тип:"has",has:"has"};
            const kinds={фото:"image",изображение:"image",файл:"file",ссылка:"link",музыка:"music",голосовое:"voice",закреп:"pinned"};
            search.text=search.text.replace(/(?:^|\s)([^:\s]+):([^\s]+)/gu,(original,key,value)=>{
                const field=aliases[key.toLowerCase()]; if(!field) return original;
                if((field==="before" || field==="after") && !/^\d{4}-\d{2}-\d{2}$/.test(value))return original;
                if(field==="has" && !["file","image","link","music","voice","pinned"].includes(kinds[value] || value))return original;
                search[field]=field==="has" ? kinds[value] || value : value; return " ";
            }).trim();
            right.value="search"; void doSearch();
        }
        let committedSearch = "";
        let searchCursor = null;
        let searchRequest;
        async function doSearch(append = false) {
            if (append && (!searchCursor || searching.value)) return;
            searchRequest?.abort();
            const controller = new AbortController();
            searchRequest = controller;
            const request = ++searchRevision;
            searching.value = true;
            try {
                const params = new URLSearchParams(append ? committedSearch : "");
                if (append) params.set("cursor", searchCursor);
                else {
                    if (search.scope === "space" && spaceId.value) params.set("spaceId", spaceId.value);
                    else if (search.scope !== "all" && thread.value) params.set("chatId", thread.value.id);
                    else if (search.scope !== "all") return;
                    const authorName = search.author.trim().replace(/^@/, "").toLowerCase();
                    if (authorName) {
                        const users = await api("users?search=" + encodeURIComponent("@" + authorName), { signal: controller.signal });
                        const author = users.find(user => user.userName.toLowerCase() === authorName);
                        if (!author) {
                            if (request === searchRevision) {
                                results.value = []; searched.value = true; filterOpen.value = false; searchMore.value = false;
                                searchCursor = null;
                            }
                            return;
                        }
                        params.set("authorId", author.id);
                    }
                    for (const key of ["text", "has", "mention"]) if (search[key].trim()) params.set(key, search[key].trim());
                    if (search.after) params.set("after", new Date(search.after + "T00:00:00").toISOString());
                    if (search.before) params.set("before", new Date(search.before + "T00:00:00").toISOString());
                    if (search.oldest) params.set("oldest", "true");
                }
                const page = await api("messages/search/page?" + params, { signal: controller.signal });
                if (request !== searchRevision) return;
                const seen = new Set(results.value.map(item => item.id));
                results.value = append ? [...results.value, ...page.items.filter(item => !seen.has(item.id))] : page.items;
                if (!append) committedSearch = params.toString();
                searchCursor = page.next;
                searchMore.value = !!searchCursor;
                searched.value = true;
                if (!append) filterOpen.value = false;
            } catch (failure) { if (!controller.signal.aborted && request === searchRevision) error.value = failure.message; }
            finally { if (request === searchRevision) searching.value = false; }
        }

        function jump(message) {
            if (message.chatId !== thread.value?.id) pick(chats.value.find(chat => chat.id === message.chatId), true);
            right.value = "";
            jumpTo.value = null;
            void Vue.nextTick(() => { jumpTo.value = message.id; });
        }


        let transfer;
        function forward(items) {
            forwarded.value = Array.isArray(items) ? items : [items];
            transfer=new Map();
            openDialog("forward");
        }
        async function forwardTo(chat) {
            if (saving.value) return;
            saving.value=true;
            try {
                const result = await forwardMessages(forwarded.value, chat.id, transfer);
                dialog.value=""; pick(chat); jump({chatId:chat.id,id:result.id});
            } catch(e) {dialogError.value=e.message;} finally {saving.value=false;}
        }

        return { library, mediaEntries, showLibrary, adminSections, adminSection, selectAdminSection, openCalls, openHelp, closeHelp, mobileTabs, mobileLayout, activeMobileTab, filteredSpaces, openMobileTab, mobileProfilePage,
            leftCollapsed, leftPanelHide, leftPanelShow, toggleLeftPanel, callChatCollapsed, callChatHidden, toggleCallChat,
            moduleUi, moduleScreen, moduleTitle, moduleBusy, decorations, openModule, closeDialog, dialogRoot, updatedModule, navigateModule,
            pinsOnPhone, pinsScreen, pinsTrigger, closeMobilePins, minimizeCall, commitSearch, forward, settingsPage, openAdmin, logout, profileId, openProfile, openSharedChat, sections, channelList, deleteTarget, confirmDelete, openChannel, refreshChannels, me, chats, spaces, selected, space, spaceId, thread, media, showCall, mobileChat, sidebarPage, listSearch,
            listInput, listQuery, right, error, incoming, incomingChat, declineIncoming, liveEvent, presence, roomPresence, participantsIn, callProfiles, activeCalls, members, sidebarChats,
            channelGroups, dialog, draft, userQuery, people, dialogError, saving, forwarded, pins, jumpTo, hoverSpace,
            search, filterOpen, filterDialog, filterDraft, openFilters, applyFilters, refreshParticipants, results, searched, searching, searchMore, threadTypists, pinsMore, pinsLoading, loadPins,
            nameOf, chatIcon, shortDate, timeLabel, pick, home, pickSpace, openListSearch, openDialog, unreadFor,
            newChat, choose, saveDialog, join, startCall, spaceDeleted, placeGroupCall, callDraft, resumeCall, togglePanel, doSearch, jump, forwardTo, scheduleRefresh };
    },
    template: `
      <div v-if="me" class="chat-workspace" :class="{ 'chat-mobile-open': mobileChat, 'chat-has-side': sidebarPage !== 'help' && (right || showCall && thread && !callChatHidden), 'chat-sidebar-collapsed': leftCollapsed, 'chat-help-open': sidebarPage === 'help' }">
        <nav class="chat-rail" aria-label="Разделы">
          <button type="button" class="chat-logo" title="Чаты" aria-label="Чаты" :aria-pressed="!spaceId && sidebarPage === 'chats'" @click="home">
            <qsock-logo :size="42"></qsock-logo><small v-if="unreadFor(null)" class="chat-rail-count" :aria-label="'Непрочитанных: ' + unreadFor(null)">{{ Math.min(999, unreadFor(null)) }}</small></button>
          <div v-for="item in spaces" :key="item.id" class="chat-space-link" @mouseenter="hoverSpace = item.id" @mouseleave="hoverSpace = null">
            <button type="button" class="chat-space-btn" :aria-label="item.name" :aria-pressed="spaceId === item.id" @click="pickSpace(item)">
              <avatar :id="item.id" :name="item.name" :version="item.avatarVersion" kind="space" :size="42"></avatar>
              <small v-if="unreadFor(item.id)" class="chat-rail-count" :aria-label="'Непрочитанных: ' + unreadFor(item.id)">{{ Math.min(999, unreadFor(item.id)) }}</small></button>
            <div v-if="hoverSpace === item.id" class="chat-flyout space-peek" role="tooltip"><strong>{{ item.name }}</strong>
              <template v-for="room in chats.filter(c => c.spaceId === item.id && participantsIn(c.id).length)" :key="room.id">
                <div class="space-peek-room"><material-icon name="VolumeUpOutlined" :size="16"></material-icon><small>{{ room.name }}</small><div class="space-peek-people"><avatar v-for="person in participantsIn(room.id)" :key="person.userId"
                  :id="person.userId" :name="person.name" :version="person.avatarVersion" :size="21" :title="person.name"></avatar></div></div></template>
            </div>
          </div>
          <icon-button icon="AddOutlined" label="Добавить пространство" @click="openDialog('space')"></icon-button>
          <module-control :ui="moduleUi" target="workspace.active-calls" icon="CallOutlined" label="Активные звонки" :active="sidebarPage === 'calls'"
            @activate="openCalls" @open="openModule"></module-control>
          <ui-outlet name="sidebar"></ui-outlet>
          <module-open-buttons :screens="mediaEntries" @open="openModule"></module-open-buttons>
          <icon-button v-if="me.isAdmin" icon="SecurityOutlined" label="Панель администратора"
            :active="sidebarPage === 'admin'" :aria-pressed="sidebarPage === 'admin'" @click="openAdmin"></icon-button>
          <module-open-buttons :screens="moduleUi.at('sidebar').filter(e=>e.ui?.style!=='workspace')" @open="openModule"></module-open-buttons>
          <icon-button v-if="leftCollapsed" ref="leftPanelShow" icon="KeyboardDoubleArrowRightOutlined"
            label="Показать боковую панель" @click="toggleLeftPanel"></icon-button>
        </nav>
        <aside class="chat-sidebar"><panel-divider side="left" @collapse="toggleLeftPanel"></panel-divider>
          <header class="chat-side-head">
            <template v-if="listSearch && (sidebarPage === 'chats' || sidebarPage === 'spaces')">
              <search-box>
                <input ref="listInput" v-model="listQuery" type="search" class="input" placeholder="Поиск"
                  :aria-label="sidebarPage === 'spaces' ? 'Поиск в списке пространств' : 'Поиск в списке чатов'" @keydown.esc="openListSearch"></search-box>
              <icon-button icon="CloseOutlined" label="Закрыть поиск" @click="openListSearch"></icon-button>
            </template>
            <template v-else>
              <icon-button v-if="mobileLayout && sidebarPage === 'chats' && space" icon="ArrowBackOutlined"
                label="К списку пространств" @click="openMobileTab('spaces')"></icon-button>
              <icon-button v-if="sidebarPage === 'profile' && mobileProfilePage" icon="ArrowBackOutlined"
                label="Назад к профилю" @click="mobileProfilePage = ''"></icon-button>
              <icon-button v-if="mobileLayout && sidebarPage === 'admin'" icon="ArrowBackOutlined"
                label="К чатам" @click="home"></icon-button>
              <h1>{{ sidebarPage === 'media' ? library.state.entry.title : sidebarPage === 'admin' ? 'Администрирование' : sidebarPage === 'calls' ? 'Звонки' : sidebarPage === 'spaces' ? 'Пространства' :
                sidebarPage === 'profile' ? ({theme:'Оформление', sessions:'Активные сеансы'}[mobileProfilePage] || 'Профиль') : space?.name || 'Чаты' }}</h1>
              <icon-button v-if="sidebarPage === 'chats' || sidebarPage === 'spaces'" icon="SearchOutlined" label="Поиск по списку" @click="openListSearch"></icon-button>
              <icon-button v-if="sidebarPage === 'spaces'" icon="AddOutlined" label="Добавить пространство" @click="openDialog('space')"></icon-button>
              <icon-button v-if="!space && sidebarPage === 'chats'" icon="ChatBubbleOutlineOutlined" label="Новый чат" @click="newChat()"></icon-button>
              <icon-button v-if="space && sidebarPage === 'chats'" icon="NotificationsOutlined" label="Уведомления пространства" @click="openDialog('spaceNotifications')"></icon-button>
              <icon-button v-if="space && (space.canManage || me.isAdmin) && sidebarPage === 'chats'" icon="ManageAccountsOutlined" label="Настройки пространства" @click="openDialog('spaceSettings')"></icon-button>
              <icon-button v-if="space?.canManage && sidebarPage === 'chats'" icon="CreateNewFolderOutlined" label="Создать раздел" data-create-section @click="channelList?.createSection()"></icon-button>
              <icon-button v-if="space?.canManage && sidebarPage === 'chats'" icon="AddOutlined" label="Создать канал" @click="openDialog('channel')"></icon-button>
              <ui-outlet name="navigation.header"></ui-outlet>
              <module-open-buttons v-if="space && sidebarPage === 'chats'" :screens="moduleUi.at('space')" menu @open="openModule"></module-open-buttons>
              <module-open-buttons v-if="mobileLayout && !space && sidebarPage === 'chats'" :screens="moduleUi.at('sidebar')" menu @open="openModule"></module-open-buttons>
            </template>
            <icon-button v-if="!mobileLayout" ref="leftPanelHide" icon="KeyboardDoubleArrowLeftOutlined"
              label="Скрыть боковую панель" @click="toggleLeftPanel"></icon-button>
          </header>
          <profile-panel v-if="sidebarPage === 'profile'" class="chat-mobile-profile" :id="me.id" :me="me"
            :presence="presence[me.id]" v-model:page="mobileProfilePage" @updated="me=$event;scheduleRefresh()" @logout="logout" @help="openHelp">
            <template #actions>
              <button v-if="me.isAdmin" class="btn" type="button" @click="openAdmin">
                <material-icon name="SecurityOutlined" :size="18" aria-hidden="true"></material-icon>Панель администратора
              </button>
            </template>
          </profile-panel>
          <div v-else class="chat-list">
            <ui-tree v-if="sidebarPage==='media'" :node="library.state.entry.regions?.navigation" :scope="library.scope" @dispatch="library.dispatch">
                <template #Collections><media-nav :lib="library" @choose="library.choose($event);mobileChat=true"></media-nav></template>
            </ui-tree>
            <template v-else-if="sidebarPage === 'admin'">
              <nav v-if="me.isAdmin" class="chat-admin-nav" aria-label="Разделы администрирования">
                <button v-for="item in adminSections" :key="item.id" type="button" class="chat-list-row"
                  :aria-current="adminSection.id === item.id ? 'page' : null" @click="selectAdminSection(item)">
                  <material-icon :name="item.icon" :size="20" aria-hidden="true"></material-icon>
                  <span><b>{{ item.label }}</b></span>
                </button>
              </nav>
              <p v-else-if="mobileLayout" class="feedback" data-kind="error" role="alert">Доступ разрешён только администратору.</p>
            </template>
            <template v-else-if="sidebarPage === 'spaces'">
              <button v-for="item in filteredSpaces" :key="item.id" class="chat-list-row chat-mobile-space-row" type="button" @click="pickSpace(item)">
                <avatar :id="item.id" :name="item.name" :version="item.avatarVersion" kind="space" :size="42"></avatar>
                <span><b>{{ item.name }}</b></span>
                <small v-if="unreadFor(item.id)" class="chat-rail-count" :aria-label="'Непрочитанных: ' + unreadFor(item.id)">{{ Math.min(999, unreadFor(item.id)) }}</small>
                <material-icon name="ChevronRightOutlined" :size="19" aria-hidden="true"></material-icon>
              </button>
              <p v-if="!filteredSpaces.length" class="chat-empty">{{ listQuery ? 'Ничего не найдено' : 'Пространств пока нет' }}</p>
            </template>
            <template v-else-if="sidebarPage === 'calls'">
              <button v-for="call in activeCalls" :key="call.id" type="button" class="chat-list-row" :disabled="media.connecting"
                :aria-label="(call.connected ? 'Открыть звонок: ' : 'Подключиться: ') + call.chat.name"
                @click="call.connected ? resumeCall() : join(call.chat, call)">
                <chat-avatar v-if="call.chat.type !== 'room'" :chat="call.chat" :size="32" decorative></chat-avatar>
                <material-icon v-else name="CallOutlined" :size="23"></material-icon><span><b>{{ call.chat.name }}</b><small>{{ call.connected ? 'Вы в звонке' : 'Подключиться' }}</small></span></button>
              <p v-if="!activeCalls.length" class="chat-empty">Сейчас нет активных звонков</p>
            </template>
            <template v-else-if="space">
              <space-channel-list ref="channelList" :key="space.id" :space="space" :groups="channelGroups" :sections="sections"
                :selected="selected?.id" :filtered="!!listQuery" :participants="participantsIn"
                @select="openChannel" @changed="refreshChannels" @error="error = $event"
                @delete-section="confirmDelete('sectionDelete', $event)" @delete-channel="confirmDelete('channelDelete', $event)">
              </space-channel-list>
            </template>
            <template v-else>
              <chat-list-item v-for="chat in sidebarChats" :key="chat.id" :chat="chat"
                :presence="presence[chat.directUserId]" :active="selected?.id === chat.id" @click="pick(chat)" @delete="confirmDelete('chatDelete', $event)"></chat-list-item>
              <p v-if="!sidebarChats.length" class="chat-empty">{{ listQuery ? 'Ничего не найдено' : 'Список пока пуст' }}</p>
            </template>
          </div>
        </aside>
        <nav v-if="mobileLayout" class="chat-mobile-nav" aria-label="Основные разделы">
          <button v-for="item in mobileTabs" :key="item.page" type="button" class="chat-mobile-tab"
            :aria-label="item.title" :aria-current="activeMobileTab === item.page ? 'page' : null" @click="openMobileTab(item.page)">
            <span class="chat-mobile-tab-icon" :class="{ 'chat-mobile-tab-image': item.page === 'chats' || item.page === 'profile' }" aria-hidden="true">
              <qsock-logo v-if="item.page === 'chats'" :size="44" full-bleed></qsock-logo>
              <avatar v-else-if="item.page === 'profile'" :id="me.id" :name="nameOf(me)" :version="me.avatarVersion" :size="44" decorative></avatar>
              <material-icon v-else :name="item.icon" :size="26"></material-icon>
              <small v-if="item.page === 'chats' && unreadFor(null)" class="chat-rail-count">{{ Math.min(999, unreadFor(null)) }}</small>
            </span>
          </button>
        </nav>
        <div class="chat-sidebar-bottom" :class="{ 'chat-mobile-call-dock': media.callChat }">
            <ui-outlet name="navigation.footer"></ui-outlet>
            <div v-if="media.callChat" class="chat-call-dock">
              <call-connection :media="media" @resume="resumeCall"></call-connection>
              <icon-button icon="CallEndOutlined" :label="media.active ? 'Отключиться' : 'Закрыть состояние звонка'" danger :disabled="media.connecting" @click="media.hangup()"></icon-button>
              <div v-if="media.active"><icon-button :icon="media.camera ? 'VideocamOutlined' : 'VideocamOffOutlined'" label="Камера" :active="media.camera"
                :disabled="media.busy.has('camera')" @click="media.toggle('camera')"></icon-button>
                <icon-button icon="ScreenShareOutlined" label="Демонстрация экрана" :active="media.screen" :disabled="media.busy.has('screen')" @click="media.toggle('screen')"></icon-button></div>
            </div>
            <div class="chat-profile-dock">
              <button type="button" class="chat-profile-trigger" :aria-label="'Профиль ' + nameOf(me)" @click="openProfile(me.id)">
                <avatar :id="me.id" :name="nameOf(me)" :version="me.avatarVersion" :presence="presence[me.id]" :size="34" decorative></avatar>
                <span><b>{{ nameOf(me) }}</b><small :title="me.customStatus || null">{{ me.customStatus || '@' + me.userName }}</small></span>
              </button>
              <audio-controls :media="media"></audio-controls>
              <icon-button icon="SettingsOutlined" label="Профиль и настройки" @click="openProfile(me.id)"></icon-button>
            </div>
        </div>
        <ui-tree v-if="library.state.dialog" :node="library.state.entry?.regions?.dialog" :scope="library.scope">
            <template #Dialog><media-dialog :lib="library" :chats="chats"></media-dialog></template>
        </ui-tree>
        <media-panel v-if="sidebarPage==='media'" :lib="library" :mobile="mobileLayout" @back="mobileChat=false"></media-panel>
        <help-button v-else-if="sidebarPage === 'help'" inline @exit="closeHelp"></help-button>
        <main v-else-if="sidebarPage === 'admin'" class="chat-main chat-admin-main">
          <template v-if="me.isAdmin">
            <header class="chat-main-head chat-admin-head">
              <icon-button class="chat-mobile-back" icon="ArrowBackOutlined" label="К разделам администрирования"
                @click="mobileChat = false"></icon-button>
              <material-icon :name="adminSection.icon" :size="21" aria-hidden="true"></material-icon>
              <div class="chat-title"><h2>{{ adminSection.title || adminSection.label }}</h2></div>
            </header>
            <admin-panel :key="adminSection.id" :section="adminSection.id"></admin-panel>
          </template>
          <div v-else-if="!mobileLayout" class="admin-content">
            <p class="feedback" data-kind="error" role="alert">Доступ разрешён только администратору.</p>
          </div>
        </main>
        <main v-else class="chat-main" :inert="pinsOnPhone">
          <header v-if="selected" class="chat-main-head">
            <icon-button class="chat-mobile-back" icon="ArrowBackOutlined" label="Назад к списку" @click="mobileChat = false; right = ''"></icon-button>
            <div v-if="selected.directUserId" class="chat-title chat-peer-title">
              <button type="button" class="chat-profile-trigger" :aria-label="'Профиль ' + selected.name" @click="openProfile(selected.directUserId)">
                <chat-avatar :chat="selected" :presence="presence[selected.directUserId]" :size="32" decorative></chat-avatar>
                <span>{{ selected.name }}</span>
              </button>
            </div>
            <template v-else>
              <chat-avatar v-if="selected.type === 'group'" :chat="selected" :size="32"></chat-avatar>
              <material-icon v-else :name="chatIcon(selected)" :size="23"></material-icon>
              <div class="chat-title"><h2>{{ selected.icon ? selected.icon + ' ' : '' }}{{ selected.name }}</h2><small v-if="selected.description">{{ selected.description }}</small></div>
            </template>
            <div class="chat-head-actions">
              <icon-button v-if="!showCall && selected.type !== 'channel'" icon="CallOutlined" label="Подключиться к звонку" :disabled="media.connecting" @click="startCall(selected)"></icon-button>
              <icon-button v-if="!showCall && !selected.spaceId" icon="VideocamOutlined" label="Видеозвонок" :disabled="media.connecting" @click="startCall(selected, true)"></icon-button>
              <icon-button v-if="showCall" icon="RemoveOutlined" label="Свернуть звонок" @click="minimizeCall"></icon-button>
              <icon-button v-if="showCall && thread && !mobileLayout" icon="ChatBubbleOutlineOutlined"
                :label="callChatHidden ? 'Показать чат звонка' : 'Скрыть чат звонка'"
                :active="!callChatHidden" @click="toggleCallChat"></icon-button>
              <icon-button v-if="thread && !thread.directUserId" icon="NotificationsOutlined" label="Уведомления чата" @click="openDialog('chatNotifications')"></icon-button>
              <icon-button v-if="thread" ref="pinsTrigger" icon="PushPinOutlined" label="Закреплённые" :active="right === 'pins'" @click="togglePanel('pins')"></icon-button>
              <module-control v-if="!selected.spaceId" :ui="moduleUi" target="chat.new-group" icon="GroupAddOutlined" label="Новый групповой чат с участниками" @activate="newChat('group', true)" @open="openModule"></module-control>
              <module-control v-if="selected.canManage && selected.type !== 'direct'" :ui="moduleUi" target="chat.details" icon="EditOutlined" label="Настройки чата" @activate="openDialog('details', selected.type)" @open="openModule"></module-control>
              <ui-outlet name="chat.header"></ui-outlet>
              <module-open-buttons :screens="moduleUi.at('chat')" menu @open="openModule"></module-open-buttons>
              
              <icon-button v-if="thread && !selected.directUserId" icon="PeopleOutlineOutlined" label="Участники"
                :active="right === 'people'" @click="togglePanel('people')"></icon-button>
            </div>
            <icon-button class="compact-search" v-if="right !== 'search'" icon="SearchOutlined" label="Открыть поиск" @click="togglePanel('search'); $nextTick(() => $refs.messageQuery.focus())"></icon-button>
            <form class="chat-head-search" :class="{ 'search-open': right === 'search' }" @submit.prevent="commitSearch()">
              <search-box action>
              <template #before><icon-button icon="TuneOutlined" label="Фильтры" @click="openFilters"></icon-button></template>
              <button v-for="[key,title] in [['author','от'],['mention','@'],['has','тип'],['after','с'],['before','до']].filter(([key])=>search[key])" type="button" class="search-chip" :title="'Снять фильтр '+title" @click="search[key]='';doSearch()">{{title}}: {{search[key]}} ×</button>
              <input class="input" v-model="search.text" type="search" :placeholder="'Искать в «' + (thread?.name || selected.name) + '»'" aria-label="Искать сообщения" ref="messageQuery" @focus="right === 'search' || togglePanel('search')" @keydown.esc="right=''; $event.target.blur()">
              <template #after><icon-button v-if="right === 'search'" icon="CloseOutlined" label="Закрыть поиск сообщений" @click="right = ''"></icon-button></template>
              </search-box>
            </form>
          </header>
          <p v-if="error" class="feedback chat-main-error" data-kind="error" role="alert">{{ error }}
            <icon-button icon="CloseOutlined" label="Закрыть" @click="error = ''"></icon-button></p>
          <template v-if="selected">
            <call-stage v-if="showCall" :people="media.people" :media="media" :profiles="callProfiles" :me="me"></call-stage>
            <div v-if="thread" v-show="!callChatHidden" class="chat-thread-slot" :class="{ 'chat-thread-side': showCall }">
              <panel-divider v-if="showCall" side="right" @collapse="callChatCollapsed = true"></panel-divider><div v-if="showCall" class="chat-thread-side-title"><material-icon :name="chatIcon(thread)" :size="18"></material-icon>{{ thread.name }}</div>
              <chat-thread :key="thread.id" :chat="thread" :me="me" :focused="mobileChat && !callChatHidden"
                :live-event="liveEvent" :jump-to="jumpTo" :presence="presence" :typists="threadTypists"
                @updated="scheduleRefresh" @forward="forward"></chat-thread>
            </div>
          </template>
          <div v-else class="chat-landing">
            <p class="text-muted">{{ space ? 'Выбери канал или голосовую комнату слева' : 'Выбери чат слева или создай новый' }}</p>
          </div>
        </main>
        <aside v-if="right" class="chat-inspector" :class="{ 'chat-inspector-pins': pinsOnPhone }"
          :aria-labelledby="pinsOnPhone ? 'pinned-screen-title' : undefined"
          @keydown.esc="pinsOnPhone && closeMobilePins()"><panel-divider side="right" @collapse="right = ''"></panel-divider>
          <header v-if="pinsOnPhone" ref="pinsScreen" class="chat-side-head chat-pins-head">
            <icon-button icon="ArrowBackOutlined" label="Назад к переписке" @click="closeMobilePins"></icon-button>
            <h2 id="pinned-screen-title">Закреплённые сообщения</h2>
          </header>
          <div v-if="right === 'search'" class="chat-inspector-body">
            <div class="chat-search-row"><span v-if="searched" class="chat-result-count">{{results.length}}{{searchMore ? '+' : ''}} результатов</span><icon-button icon="SortOutlined" :label="search.oldest?'Сначала новые':'Сначала старые'" :active="search.oldest" @click="search.oldest=!search.oldest;doSearch()"></icon-button></div>
            <dialog ref="filterDialog" class="card chat-modal chat-filter-dialog" aria-label="Фильтры поиска" @close="filterOpen = false">
              <header><h2>Фильтры</h2><icon-button icon="CloseOutlined" label="Закрыть фильтры" @click="filterOpen = false"></icon-button></header>
              <form class="chat-filter-fields" @submit.prevent="applyFilters">
                <text-field label="От пользователя" icon="PersonOutlineOutlined" v-model="filterDraft.author" placeholder="@логин"></text-field>
                <text-field label="С упоминанием" icon="AlternateEmailOutlined" v-model="filterDraft.mention" placeholder="@логин"></text-field>
                <select-field label="Содержит" v-model="filterDraft.has"><option value="">Любые данные</option>
                  <option value="link">Ссылку</option><option value="file">Вложение</option><option value="image">Фото</option>
                  <option value="voice">Голосовое сообщение</option><option value="music">Музыку</option><option value="pinned">Закреплённое сообщение</option></select-field>
                <select-field label="Область поиска" v-model="filterDraft.scope">
                  <option v-if="thread" value="chat">Эта беседа</option><option value="all">Все беседы</option><option v-if="spaceId" value="space">Всё пространство</option></select-field>
                <date-field label="Начиная с" v-model="filterDraft.after"></date-field>
                <date-field label="До" v-model="filterDraft.before"></date-field>
                <label class="checkbox-row"><input v-model="filterDraft.oldest" class="checkbox" type="checkbox">Сначала старые</label>
                <button type="button" class="btn" @click="Object.assign(filterDraft,{author:'',mention:'',has:'',after:'',before:'',scope:thread?'chat':'space',oldest:false})"><material-icon name="ClearAllOutlined" :size="18"></material-icon>Сбросить фильтры</button>
                <button type="submit" class="btn btn-primary"><material-icon name="CheckOutlined" :size="18"></material-icon>Применить фильтры</button>
              </form>
            </dialog>
            
            <div v-for="item in results" :key="item.id" class="chat-result chat-message" tabindex="0" role="link"
                @click="jump(item)" @keydown.enter.self="jump(item)"><message-content :message="item" :presence="presence" :me="me" @reply-target="jump({ ...item, id:$event })" @photo-jump="jump({ chatId: $event.chatId, id: $event.messageId })"></message-content>
            </div>
            <button v-if="searchMore" type="button" class="btn" :disabled="searching" @click="doSearch(true)"><material-icon name="ExpandMoreOutlined" :size="18"></material-icon>Ещё результаты</button>
          </div>
          <div v-else-if="right === 'pins'" class="chat-inspector-body">
            <p v-if="!pins.length" class="text-muted">{{ pinsLoading ? 'Загрузка…' : 'Нет закреплённых сообщений' }}</p>
            <div v-for="item in pins" :key="item.id" class="chat-result chat-message" tabindex="0" role="link"
                @click="jump(item)" @keydown.enter.self="jump(item)"><message-content :message="item" :presence="presence" :me="me" @reply-target="jump({ ...item, id:$event })" @photo-jump="jump({ chatId: $event.chatId, id: $event.messageId })"></message-content>
            </div>
            <button v-if="pinsMore" type="button" class="btn" :disabled="pinsLoading" @click="loadPins(true)">
              <material-icon name="ExpandMoreOutlined" :size="18"></material-icon>Ещё закреплённые сообщения
            </button>
          </div>
          <participant-panel v-else :members="members" :presence="presence" :me="me" :space="space"
            :chat="selected" :decorations="decorations" @changed="refreshParticipants"></participant-panel>
        </aside>
        <incoming-call-dialog v-if="incoming" :key="incoming.id" :call="incoming" :chat="incomingChat" :media="media"
          @accept="join(incomingChat, incoming, $event)" @decline="declineIncoming"></incoming-call-dialog>
        <div v-if="dialog" class="chat-modal-backdrop" @click.self="closeDialog">
          <section ref="dialogRoot" tabindex="-1" v-resize-transition="dialog === 'new' ? draft.type : dialog" class="chat-modal card" :class="{ 'profile-window': dialog === 'profile', 'module-window': dialog === 'module' }" role="dialog" aria-modal="true" aria-labelledby="dialog-title">
            <header :class="{ 'profile-controls': dialog === 'profile', 'profile-subpage-controls': dialog === 'profile' && settingsPage }"><h2 id="dialog-title" :class="{ 'sr-only': dialog === 'profile' }">{{ {module:moduleTitle, callRecipients:'Кому позвонить', spaceSettings:'Настройки пространства', spaceNotifications:'Уведомления пространства', chatNotifications:'Уведомления чата', profile:'Профиль', sectionDelete:'Удалить раздел', channelDelete:'Удалить канал', chatDelete:'Удалить чат', new:'Новый чат', space:'Добавить пространство', channel:'Создать канал', details:'Настройки чата', forward:'Переслать сообщение'}[dialog] }}</h2>
              <icon-button v-if="dialog === 'profile' && settingsPage" class="profile-page-back" icon="ArrowBackOutlined" label="Назад"
                @click="settingsPage = ''"></icon-button>
              <icon-button icon="CloseOutlined" label="Закрыть" :disabled="saving || moduleBusy" @click="closeDialog"></icon-button></header>
            <module-screen v-if="dialog === 'module'" :key="moduleScreen.entry.key"
              :entry="moduleScreen.entry" :context="moduleScreen.context" @navigate="navigateModule"
              @busy="moduleBusy = $event" @title="moduleTitle = $event" @updated="updatedModule"></module-screen>
            <call-recipients v-else-if="dialog === 'callRecipients'" :chat="callDraft.chat" :user-id="me.id"
              :camera="callDraft.camera" @start="placeGroupCall"></call-recipients>
            <notification-settings v-else-if="(dialog === 'spaceNotifications' && space) || (dialog === 'chatNotifications' && thread)"
              :space="space" :chat="dialog === 'chatNotifications' ? thread : null" :user-id="me.id"
              :space-chats="chats.filter(chat => chat.spaceId === space?.id)"
              @left="spaceDeleted"></notification-settings>
            <space-settings v-else-if="dialog==='spaceSettings' && space" :space="space" @updated="scheduleRefresh"
              @deleted="spaceDeleted"></space-settings>
            <profile-panel v-else-if="dialog === 'profile'" class="profile-window-body" :id="profileId" :me="me"
              :presence="presence[profileId]" v-model:page="settingsPage" @updated="me=$event;scheduleRefresh()" @chat="openSharedChat" @logout="logout" @help="openHelp"></profile-panel>
            <form v-else-if="dialog === 'sectionDelete' || dialog === 'channelDelete' || dialog === 'chatDelete'" class="form" @submit.prevent="saveDialog">
              <p v-if="dialog === 'sectionDelete'">Удалить раздел «{{ deleteTarget }}»? Каналы останутся в пространстве.</p>
              <p v-else-if="dialog === 'chatDelete'">Чат «{{ deleteTarget?.name }}» и его история будут удалены у всех участников.</p>
              <p v-else>Удалить {{ deleteTarget?.type === 'room' ? 'голосовую комнату' : 'канал' }} «{{ deleteTarget?.name }}»?</p>
              <p v-if="dialogError" class="feedback" data-kind="error" role="alert">{{ dialogError }}</p>
              <button type="submit" class="btn chat-danger" :disabled="saving"><material-icon name="DeleteOutlineOutlined" :size="18"></material-icon>Удалить</button>
            </form>
            <template v-else-if="dialog === 'forward'">
              <p v-if="dialogError" class="feedback" data-kind="error" role="alert">{{ dialogError }}</p>
              <button v-for="chat in chats.filter(item => item.type !== 'room' && item.canWrite)" :key="chat.id"
                type="button" class="chat-list-row" @click="forwardTo(chat)"><chat-avatar v-if="chat.type === 'group'" :chat="chat" :size="28" decorative></chat-avatar>
                <material-icon v-else :name="chatIcon(chat)" :size="20"></material-icon><b>{{ chat.name }}</b></button>
            </template>
            <form v-else class="form" @submit.prevent="saveDialog">
              <div v-if="dialog === 'new'" class="chat-tabs" :data-mode="draft.type" aria-label="Тип чата">
                <button v-for="[type, label] in [['direct','Личный'], ['group','Групповой']]" :key="type"
                  type="button" class="btn" :aria-pressed="draft.type === type" @click="draft.type = type; draft.users = []"><material-icon :name="type === 'direct' ? 'PersonOutlineOutlined' : 'GroupOutlined'" :size="18"></material-icon>{{ label }}</button></div>
              <select-field v-if="dialog === 'channel'" label="Тип канала" v-model="draft.type"><option value="channel">Текстовый канал</option><option value="room">Голосовая комната</option></select-field>
              <emoji-field v-if="dialog !== 'new' || draft.type !== 'direct'" label="Название" v-model="draft.name" required :maxlength="100" placeholder="Например, Общий"></emoji-field>
              <template v-if="dialog !== 'space' && draft.type !== 'direct'">
                <emoji-field label="Краткое описание" v-model="draft.description" :maxlength="200" placeholder="О чём здесь общаются"></emoji-field>
                
                <select-field v-if="dialog === 'channel' || dialog === 'details' && spaceId" label="Раздел" v-model="draft.category"><option value="">Без раздела</option><option v-for="name in sections" :key="name">{{ name }}</option></select-field>
                <select-field v-if="draft.type === 'room'" label="Текстовый канал" v-model="draft.discussionChannelId" required>
                  <option value="" disabled>Выберите канал обсуждения</option><option v-for="chat in chats.filter(item => item.spaceId === spaceId && item.type === 'channel')" :key="chat.id" :value="chat.id">{{ chat.name }}</option></select-field>
              </template>
              <template v-if="dialog === 'new'">
                <label class="field">{{ draft.type === 'direct' ? 'Собеседник' : 'Участники' }}<search-box><input class="input" type="search" v-model="userQuery" placeholder="Имя или @логин"></search-box></label>
                <div v-if="draft.type === 'group' && draft.users.length" class="chat-chip-list"><button v-for="person in draft.users" :key="person.id" type="button" class="chat-text-btn chat-chip" @click="draft.users = draft.users.filter(user => user.id !== person.id)">{{ nameOf(person) }} ×</button></div>
                <div class="chat-user-results"><button v-for="person in people" :key="person.id" type="button" class="chat-list-row"
                  :aria-pressed="draft.users.some(user => user.id === person.id)" @click="choose(person)">
                  <avatar :id="person.id" :name="nameOf(person)" :version="person.avatarVersion" :size="30"></avatar>
                  <span><b>{{ nameOf(person) }}</b><small>{{ '@' + person.userName }}</small></span></button></div>
              </template>
              <p v-if="dialogError" class="feedback" data-kind="error" role="alert">{{ dialogError }}</p>
              <button v-if="dialog !== 'new' || draft.type !== 'direct'" type="submit" class="btn btn-primary" :disabled="saving || dialog === 'new' && !draft.users.length"><material-icon name="CheckOutlined" :size="19"></material-icon>{{ dialog === 'details' ? 'Сохранить' : 'Создать' }}</button>
            </form>
          </section>
        </div>
      </div>
      <div v-else class="chat-landing workspace-loading"><p>{{ error || 'Загрузка чатов…' }}</p><a v-if="error" href="/login">Войти</a></div>
    `
};
