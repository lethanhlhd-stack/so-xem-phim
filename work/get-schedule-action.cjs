const url='https://yanhh3d.ee/wp-content/litespeed/js/03a615e956eea8df8a360bfa59687539.js?ver=f796468';
(async()=>{const body=await (await fetch(url)).text();const i=body.indexOf(".table_schedule-date .day-item .lichchieu");console.log(body.slice(i,i+1100));})();
