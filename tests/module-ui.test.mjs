import test from "node:test";
import assert from "node:assert/strict";
import { moduleEntries, modulePatches, composeSlot, composeControl, allowedPatch } from "../Q.Sock.Server/wwwroot/js/chat/modules/module-contract.js";

const screen = { id:"schedule", title:"Schedule", kind:"list", dataUrl:"/api/modules/moodle/schedule", location:"none" };
const manifest = { id:"moodle", schemaVersion:1, screens:[screen] };
function setup(patches) {
    const input=[{...manifest, patches}];
    const entries=moduleEntries(input);
    return { entries, patches:modulePatches(input, entries) };
}
test("append and prepend use declared screens, once per slot", () => {
    const {entries, patches}=setup([{target:"chat.toolbar", operation:"prepend",screenId:"schedule"},
        {target:"chat.toolbar",operation:"append",screenId:"schedule"}]);
    const base={key:"core/base",location:"chat"};
    assert.deepEqual(composeSlot("chat",[base,...entries],patches).map(e=>e.key),["moodle/schedule","core/base"]);
});
test("reject unknown targets, protected controls and unknown screen IDs", () => {
    const {patches}=setup([{target:"auth.logout",operation:"hide"},{target:"chat.toolbar",operation:"replace",screenId:"schedule"},
        {target:"chat.details",operation:"replace",screenId:"missing"},{target:"chat.toolbar",operation:"append",screenId:"other/schedule"}]);
    assert.deepEqual(patches,[]);
});
test("hide, update and replace only explicitly exposed controls", () => {
    const defaults={title:"Old",icon:"OldIcon"};
    const {patches}=setup([{target:"chat.details",operation:"hide"},{target:"chat.new-group",operation:"update",title:"New"},
        {target:"workspace.active-calls",operation:"replace",screenId:"schedule"}]);
    assert.equal(composeControl("chat.details",defaults,patches).visible,false);
    assert.equal(composeControl("chat.new-group",defaults,patches).title,"New");
    assert.equal(composeControl("workspace.active-calls",defaults,patches).replacement.id,"schedule");
    assert.equal(composeControl("auth.logout",defaults,patches).visible,true);
});
test("unavailable screen cannot be inserted or replace a control", async () => {
    const {entries,patches}=setup([{target:"chat.details",operation:"replace",screenId:"schedule"}]);
    assert.equal(await allowedPatch(patches[0],{},undefined,[]),false);
    assert.equal(await allowedPatch(patches[0],{},undefined,entries),true);
});
test("legacy module screens continue to work", () => {
    const entries=moduleEntries([{...manifest,screens:[{...screen,location:"sidebar"}]}]);
    assert.equal(composeSlot("sidebar",entries,[]).length,1);
});

test("admin slot accepts declared screens without inserting them in chat settings", () => {
    const {entries,patches}=setup([{target:"admin.sections",operation:"append",screenId:"schedule"}]);
    assert.deepEqual(composeSlot("admin",entries,patches).map(e=>e.key),["moodle/schedule"]);
    assert.deepEqual(composeSlot("settings",entries,patches),[]);
});


import { resolveUi, fieldKey } from "../Q.Sock.Server/wwwroot/js/chat/modules/ui-bindings.js";
test("declarative regions preserve node trees and own bindings only",()=>{
    const regions={"navigation.footer":{type:"Text",text:"{player.current.title}"}};
    const [entry]=moduleEntries([{...manifest,screens:[{...screen,kind:"ui",regions}]}]);
    const scope={player:{current:{title:"Track"}}};
    assert.equal(resolveUi(entry.regions["navigation.footer"].text,scope),"Track");
    assert.equal(resolveUi("{player.constructor}",scope),undefined);
    assert.equal(resolveUi("{player.current.toString}",scope),undefined);
    assert.equal(resolveUi("{player.current.title()}",scope),"{player.current.title()}");
    assert.equal(fieldKey("{values.date}"),"date");
    assert.equal(fieldKey("{player.title}"),undefined);
});
