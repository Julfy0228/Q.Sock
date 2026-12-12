import { readdir, readFile, writeFile } from "node:fs/promises";
import { resolve, extname, relative } from "node:path";
import { transform } from "esbuild";

// Run only in a disposable packaging checkout, before the .NET static asset manifest
// and its Brotli/gzip variants are generated. Keep module paths and Vue template strings.
const root=resolve(process.argv[2]??"Q.Sock.Server");
async function* walk(directory){
    for(const entry of await readdir(directory,{withFileTypes:true})){
        const path=resolve(directory,entry.name);
        if(entry.isDirectory())yield* walk(path);
        else if(entry.isFile()&&[".js",".css"].includes(extname(path)))yield path;
    }
}
let count=0,before=0,after=0;
for(const directory of ["wwwroot/js","wwwroot/css","Pages"]){
    for await(const path of walk(resolve(root,directory))){
        const original=await readFile(path,"utf8");
        const css=path.endsWith(".css"), scoped=path.endsWith(".cshtml.css");
        const result=await transform(original,{
            loader:css?"css":"js",sourcefile:relative(root,path),
            target:css?"esnext":"es2022",minifyWhitespace:true,
            minifySyntax:!scoped,minifyIdentifiers:!css,legalComments:"inline",
            // Do not change scoped selectors before Razor CSS isolation.
            ...(scoped?{minifySyntax:false}:{})
        });
        if(result.warnings.length)for(const warning of result.warnings)console.warn(relative(root,path),warning.text);
        before+=Buffer.byteLength(original);after+=Buffer.byteLength(result.code);count++;
        await writeFile(path,result.code);
    }
}
if(!count)throw new Error("No client assets found");
console.log(JSON.stringify({files:count,before,after,saved:before-after}));
