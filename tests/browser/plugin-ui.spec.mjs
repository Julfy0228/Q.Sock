import {test,expect} from "@playwright/test";
import {login} from "./plugin-helpers.mjs";
test("plugin UI mounts a footer and opens a nested form",async({page})=>{
    const base="/api/modules/demo";
    const layout=component=>({type:"Column",children:[{type:"Text",text:"{data.description}"},{type:component},{type:"Actions"}]});
    await page.route("**/api/modules",route=>route.fulfill({json:[{id:"demo",schemaVersion:1,screens:[
        {id:"courses",title:"Courses",kind:"list",location:"sidebar",dataUrl:base+"/courses",actions:[],ui:layout("Items"),
         regions:{"navigation.footer":{type:"Button",text:"Open courses",action:"screen.open"},"page.form":layout("Fields")}}
    ]}]}));
    await page.route("**/api/modules/demo/courses",route=>route.fulfill({json:{description:"Select course",items:[
        {title:"Science",actions:[{id:"edit",method:"GET",navigation:"screen",label:"Edit course",url:base+"/edit"}]}
    ]}}));
    await page.route("**/api/modules/demo/edit",route=>route.fulfill({json:{kind:"form",fields:[
        {id:"name",label:"Name",kind:"text",required:true}],actions:[{id:"save",method:"POST",url:base+"/save",label:"Save course"}]}}));
    let saved;
    await page.route("**/api/modules/demo/save",route=>{
        saved=route.request().postDataJSON();
        return route.fulfill({json:{message:"Updated"}});
    });
    await login(page,"browseradmin","browser admin password");
    const click=name=>page.getByRole("button",{name,exact:true}).first().click();
    await click("Open courses");
    await page.getByText("Select course",{exact:true}).waitFor();
    await click("Edit course");
    await page.locator(".module-screen input").fill("Physics");
    await click("Save course");
    await page.getByText("Updated",{exact:true}).waitFor();
    expect(saved).toEqual({name:"Physics"});
});
