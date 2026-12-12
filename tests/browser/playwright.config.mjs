import { defineConfig } from "@playwright/test";
import { resolve } from "node:path";

const root=resolve(process.env.QSOCK_BROWSER_PACKAGE??"package/server");
const state=resolve(process.env.QSOCK_BROWSER_STATE??"artifacts/browser-state");
const cert=resolve(process.env.QSOCK_BROWSER_CERT??"artifacts/browser-cert.pfx");
export default defineConfig({
    testDir:".",testMatch:"*.spec.mjs",workers:1,fullyParallel:false,timeout:60000,
    reporter:[["list"],["html",{open:"never",outputFolder:"../../artifacts/browser-report"}]],
    outputDir:"../../artifacts/browser-results",
    use:{baseURL:"https://localhost:7443",ignoreHTTPSErrors:true,trace:"retain-on-failure",screenshot:"only-on-failure",
        viewport:{width:1280,height:800},launchOptions:{args:["--use-fake-device-for-media-stream","--use-fake-ui-for-media-stream"]}},
    webServer:{
        command:"dotnet Q.Sock.Server.dll",cwd:root,url:"https://localhost:7443/health",ignoreHTTPSErrors:true,
        timeout:120000,reuseExistingServer:false,
        env:{ASPNETCORE_ENVIRONMENT:"Production",ASPNETCORE_URLS:"https://localhost:7443",
            ASPNETCORE_Kestrel__Certificates__Default__Path:cert,ASPNETCORE_Kestrel__Certificates__Default__Password:"qsock-browser-test",
            State__Directory:state,Storage__Directory:resolve(state,"storage"),
            ...(process.env.QSOCK_BROWSER_LIVEKIT_URL ? {
                LiveKit__Url:process.env.QSOCK_BROWSER_LIVEKIT_URL,
                LiveKit__ApiKey:"browserkey",LiveKit__ApiSecret:"qsock-browser-only-test-secret-0123456789"
            } : {}),
            Bootstrap__AdminUser:"browseradmin",Bootstrap__AdminPassword:"browser admin password"},
        stdout:"pipe",stderr:"pipe"
    }
});
