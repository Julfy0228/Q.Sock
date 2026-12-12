import {expect} from "@playwright/test";

export const login=async(page,user,password)=>{
    const failures=[];
    const observe=response=>{
        const path=new URL(response.url()).pathname;
        if(path.startsWith("/api/auth/")&&response.status()>=400)failures.push(path+" "+response.status());
    };
    page.on("response",observe);
    try{
    await page.goto("/login");
    await page.locator("#login").fill(user);
    await page.locator("#password").fill(password);
    await page.getByRole("button",{name:"Войти",exact:true}).click();
    await expect(page).toHaveURL(/\/chats(?:\?|$)/);
    await expect(page.locator(".chat-workspace")).toBeVisible();
    }catch(error){
        throw new Error("Browser login failed; auth responses: "+(failures.join(", ")||"none"),{cause:error});
    }finally{page.off("response",observe);}
};
export const adminPlugins=async page=>{
    await page.goto("/admin");
    await page.getByRole("button",{name:"Плагины",exact:true}).click();
    const row=page.getByRole("row").filter({hasText:"browserfixture"});
    await expect(row).toBeVisible();
    return row;
};
export const request=async(page,path,method="GET",data)=>page.evaluate(async({path,method,data})=>{
    const {token}=await import("/js/chat/chat-api.js");
    const headers={Authorization:"Bearer "+await token()};
    if(data!==undefined)headers["Content-Type"]="application/json";
    const response=await fetch("/api/"+path,{method,headers,body:data===undefined?undefined:JSON.stringify(data)});
    return {status:response.status,body:await response.json().catch(()=>null)};
},{path,method,data});
export const fixtureId="browserfixture";
