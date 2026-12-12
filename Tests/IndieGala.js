// SPDX-License-Identifier: GPL-3.0-only
// Run with node Tests/IndieGala.js. No network or account required.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const AsyncFunction = Object.getPrototypeOf(async () => {}).constructor;
const source = name => fs.readFileSync(path.join(__dirname, '..', name), 'utf8').replaceAll('""', '"');
const probe = source('IndieGalaLibrary.cs').split('JsonConvert.SerializeObject(offers) + @";')[1].split('", token);')[0];
const read = new AsyncFunction('offers','document','location','fetch','DOMParser',probe);
const product = source('StoreOwnership.cs').split('const account = document.querySelector')[1].split('if (!" + (acquire')[0];
const check = new AsyncFunction('document','userIsLogged','fetch','const account = document.querySelector'+product+'return {};');
const id = 'a095a1a9-53c9-45f7-b9f0-8031ed3287f8';
const offers = [{id, path:'/ancient-evil', title:'ANCIENT EVIL'}];
const link = href => ({getAttribute:()=>href});
const row = (outerHTML='', links=[], title='') => ({outerHTML, querySelectorAll:()=>links, querySelector:()=>({textContent:title})});
const doc = (rows=[], pages=[]) => ({querySelector:()=>null, querySelectorAll:s=>s.startsWith('ul')?rows:pages});
const run = (page, next, pathname='/library/showcase/1', api=null) => read(offers,page,
    {origin:'https://www.indiegala.com',pathname},async (url,opts)=>{
        assert.equal(opts.method || 'GET','GET');
        if(url==='/login_new/user_info') return {ok:!!api,status:403,json:async()=>api};
        assert.equal(url,'/library/showcase/2');
        return {ok:true,text:async()=>''};
    },class {parseFromString(){return next;}});
(async()=>{
    assert.equal((await run(doc())).state,'http403');
    assert.equal((await run(doc(),null,'/login')).state,'login');
    assert.deepEqual((await run(doc([row(id.toUpperCase())]))).products,[id]);
    assert.deepEqual((await run(doc([row('',[link('https://freebies.indiegala.com/ancient-evil?ref=web')])]))).products,[id]);
    assert.deepEqual((await run(doc([row('',[],'Ancient - Evil')]))).products,[id]);
    assert.deepEqual((await run(doc([row('',[],'Ancient Evil Deluxe')]))).products,[]);
    assert.deepEqual((await run(doc([], [link('/library/showcase/2')]),doc([row(id)]))).products,[id]);
    assert.deepEqual((await run(doc(),null,undefined,{user_found:true,showcase_content:{content:{user_collection:[{prod_id_key_name:id}]}}})).products,[id]);
    const inspect = text => check({querySelector:s=>s==='.header-top-user'?{querySelector:()=>null}:
        {innerText:text, querySelector:()=>null},querySelectorAll:()=>[]},true,()=>assert.fail('unexpected request'));
    assert.equal((await inspect('Already in your library')).state,'owned');
    assert.equal((await inspect('ADD TO LIBRARY')).state,undefined);
    console.log('PASS 10 IndieGala browser checks');
})().catch(err=>{console.error(err);process.exitCode=1;});
