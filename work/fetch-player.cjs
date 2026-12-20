const fs=require('fs');
async function download(url,path){
 const r=await fetch(url,{signal:AbortSignal.timeout(20000)});
 if(!r.ok)throw Error(r.status+' '+url);
 fs.writeFileSync(path,Buffer.from(await r.arrayBuffer()));
}
Promise.all([
download('https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/1.0.3800.47/microsoft.web.webview2.1.0.3800.47.nupkg','work/webview2.zip'),
download('https://yanhh3d.ee/xuyen-khong/thon-phe-tinh-khong','work/show-example.html')
]).catch(e=>{console.error(e,e.cause);process.exitCode=1;});
