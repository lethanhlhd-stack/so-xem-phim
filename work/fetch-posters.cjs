const fs=require('fs'),crypto=require('crypto');
const days=['thu-2','thu-3','thu-4','thu-5','thu-6','thu-7','chu-nhat'];
const urls=[...new Set(days.flatMap(day=>[...fs.readFileSync('work/yan-'+day+'.html','utf8').matchAll(/<img\b[^>]*?\bsrc="(https:\/\/yanhh3d\.ee\/wp-content\/uploads\/[^"]+)"/g)].map(x=>x[1])))];
(async()=>{
fs.mkdirSync('work/posters-original',{recursive:true});
let next=0,done=0;
await Promise.all(Array.from({length:5},async()=>{while(next<urls.length){
 const url=urls[next++];const hash=crypto.createHash('sha256').update(url).digest('hex');
 try{const r=await fetch(url,{signal:AbortSignal.timeout(12000)});if(!r.ok)throw Error(r.status);fs.writeFileSync('work/posters-original/'+hash+'.webp',Buffer.from(await r.arrayBuffer())); done++;}catch(e){console.error(hash,e.message);}
}}));
console.log('Poster downloads:',done,'/',urls.length);
})();
