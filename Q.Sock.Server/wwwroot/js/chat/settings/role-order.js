export function compareRoles(first, second) {
    return second.position - first.position
        || (first.name < second.name ? -1 : first.name > second.name ? 1 : 0)
        || first.id.localeCompare(second.id);
}
