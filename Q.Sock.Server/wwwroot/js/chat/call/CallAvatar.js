import Avatar from "../components/Avatar.js";
import { useAvatarColor } from "../useAvatarColor.js";

export default {
    components: { Avatar },
    props: { id: String, name: String, version: String },
    setup(props) {
        const color = useAvatarColor(() => [props.id, props.version]);
        return { color };
    },
    template: '<div class="call-avatar" :style="{ \'--call-avatar-color\': color }"><avatar :id="id" :name="name" :version="version" :size="74"></avatar></div>'
};

