import MarkdownArticle from "./MarkdownArticle.js";
import { loadArticle, loadHelpIndex } from "../services/help.js";

export default {
    components: { MarkdownArticle },
    props: { inline: Boolean },
    emits: ["exit"],
    setup(props, { emit }) {
        const dialog = Vue.ref(null);
        const body = Vue.ref(null);
        const pages = Vue.ref([]);
        const source = Vue.ref("");
        const current = Vue.ref(null);
        const trail = Vue.ref([]);
        const loading = Vue.ref(false);
        const error = Vue.ref("");
        const articleOpen = Vue.ref(false);
        let revision = 0;

        async function navigate(path, hash = "", remember = true) {
            if (remember && current.value && (path !== current.value.path || hash !== current.value.hash)) {
                trail.value.push(current.value);
            }
            current.value = { path, hash };
            source.value = "";
            loading.value = true;
            error.value = "";
            const request = ++revision;
            try {
                const markdown = await loadArticle(path);
                if (request === revision) source.value = markdown;
            } catch {
                if (request === revision) error.value = "Не удалось загрузить статью.";
            } finally {
                if (request === revision) {
                    loading.value = false;
                    await Vue.nextTick();
                    if (request === revision && body.value) {
                        body.value.scrollTop = 0;
                        if (hash) {
                            try {
                                const id = CSS.escape(decodeURIComponent(hash.slice(1)));
                                body.value.querySelector("#" + id)?.scrollIntoView();
                            } catch { /* An invalid fragment still opens the document. */ }
                        }
                    }
                }
            }
        }

        function back() {
            const previous = trail.value.pop();
            if (previous) void navigate(previous.path, previous.hash, false);
        }

        async function load() {
            if (loading.value) return;
            if (current.value) return navigate(current.value.path, current.value.hash, false);
            loading.value = true;
            error.value = "";
            try {
                const index = await loadHelpIndex();
                pages.value = index.pages;
                await navigate(index.home, "", false);
            } catch {
                error.value = "Не удалось загрузить справку.";
            } finally {
                loading.value = false;
            }
        }

        function show() {
            dialog.value.showModal();
            if (!source.value) void load();
        }

        function choose(path) {
            articleOpen.value = true;
            void navigate(path);
        }

        function exit() {
            if (props.inline) emit("exit");
            else dialog.value.close();
        }

        Vue.onMounted(() => { if (props.inline) void load(); });

        return { dialog, body, pages, source, current, trail, loading, error, navigate, back, load, show, choose, exit, articleOpen };
    },
    template: `<button v-if="!inline" type="button" class="btn help-button" aria-label="Справка" title="Справка" @click="show">
        <material-icon name="HelpOutlineOutlined" :size="21"></material-icon></button>
        <teleport to="body" :disabled="inline"><component :is="inline ? 'div' : 'dialog'" ref="dialog" :class="inline ? 'help-workspace' : 'help-dialog'" aria-label="Справка" @click.self="!inline && exit()">
            <section class="help-window" :class="{ 'help-article-open': articleOpen }">
                <header class="help-header">
                    <button class="btn help-icon" type="button" aria-label="Вернуться к предыдущей статье" :disabled="!trail.length" @click="back">
                        <material-icon name="ArrowBackOutlined" :size="20"></material-icon></button>
                    <h2>Справка</h2>
                    <button v-if="articleOpen" class="btn help-icon help-mobile-back" type="button" aria-label="К списку статей" @click="articleOpen = false">
                        <material-icon name="ListOutlined" :size="20"></material-icon></button>
                    <button class="btn help-icon" type="button" aria-label="Закрыть справку" @click="exit">
                        <material-icon name="CloseOutlined" :size="20"></material-icon></button>
                </header>
                <div class="help-layout">
                    <nav v-if="pages.length" class="help-nav" aria-label="Статьи">
                        <button v-for="page in pages" :key="page.path" type="button" class="btn"
                            :aria-current="page.path === current?.path ? 'page' : null" @click="choose(page.path)">
                            {{ page.title }}</button>
                    </nav>
                    <div class="help-content" ref="body" :aria-busy="loading">
                        <p v-if="loading" class="text-muted" role="status">Загрузка справки…</p>
                        <div v-else-if="error" class="help-error">
                            <p class="feedback" data-kind="error" role="alert">{{ error }}</p>
                            <button type="button" class="btn" @click="load">
                                <material-icon name="RefreshOutlined" :size="18"></material-icon>Повторить</button>
                        </div>
                        <markdown-article v-else-if="source" :source="source" :path="current.path" @open="navigate"></markdown-article>
                    </div>
                </div>
            </section>
        </component></teleport>`
};
