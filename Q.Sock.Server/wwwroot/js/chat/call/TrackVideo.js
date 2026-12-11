export default {
    props: { track: Object },
    setup(props) {
        const video = Vue.ref(null);
        Vue.watch(() => [video.value, props.track], ([node, track], _, cleanup) => {
            if (!node || !track?.attach) return;
            track.attach(node);
            node.controls = false;
            node.disablePictureInPicture = true;
            cleanup(() => track.detach(node));
        }, { flush: "post" });
        return { video };
    },
    template: '<video ref="video" playsinline autoplay muted></video>'
};