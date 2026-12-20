const fs=require('fs');
const urls=[...fs.readFileSync('work/yan.html','utf8').matchAll(/https:\/\/yanhh3d\.ee\/[^"']+\.js(?:\?[^"']+)?/g)].map(x=>x[0]);
Promise.all([...new Set(urls)].map(async url=>{try{const body=await (await fetch(url)).text();for(const hit of body.matchAll(/.{0,230}(?:schedule-container-ajax|table_schedule-date|data-weekday|load_schedule).{0,230}/gi))console.log(url,hit[0]);}catch{}}));
