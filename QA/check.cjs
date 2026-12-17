// Node 22+, Playwright, Edge. Only run on a disposable copy of CollegeDemo.
if(!process.env.KVE_TEST_COPY)throw Error("Запускайте через QA/check.ps1")
const {chromium}=require('playwright'),assert=require('node:assert/strict'),fs=require('fs')
const url='http://127.0.0.1:5197'
let cookie='',key,user
async function api(op='',fields={},expected=200){
 const body=new FormData()
 for(const [k,v] of Object.entries({key,...fields}))body.append(k,v)
 const res=await fetch(url+'/api'+(op?'/'+op:''),{method:op?'POST':'GET',headers:{cookie,'X-KVE':'1'},body:op?body:undefined})
 if(res.headers.has('set-cookie'))cookie=res.headers.get('set-cookie').split(';')[0]
 const txt=await res.text()
 assert.equal(res.status,expected,op+' '+txt.slice(0,200))
 return txt&&JSON.parse(txt)
}
async function login(id){user=id;await api('login',{user,password:'support-demo'})}
const file=(text,name='Раздел АР.txt')=>new File([text],name)
async function sign(kind){
 const d=(await api()).documents.find(d=>d.requestId===key&&d.kind===kind)
 await api('sign',{cert:user,doc:d.id,hash:d.hash})
}

;(async()=>{
const b=await chromium.launch({channel:'msedge',headless:true})
try{
 const p=await b.newPage({viewport:{width:1366,height:820}})
 const errors=[]
 p.on('pageerror',e=>errors.push(e.message))
 p.setDefaultTimeout(6000)
 await p.goto(url)
 await login('c1')
let s=await api()
assert.equal(s.requests.length,5)
assert(!s.requests.some(x=>x.id===5))
key=6
for(const [ext,name] of [['.png','plan.png'],['.mp4','movie.mp4']]){
 const attachment=s.messages.find(m=>m.name.endsWith(ext))
 const res=await fetch(url+'/file/m/'+attachment.id,{headers:{cookie}})
 assert.equal(res.status,200)
 fs.writeFileSync(process.env.QA+'/'+name,Buffer.from(await res.arrayBuffer()))
}
const msg=s.messages.find(x=>x.name.endsWith('.webm'))
const doc=s.documents.find(d=>d.requestId===6)
const get=async(path,status)=>{const res=await fetch(url+path,{headers:{cookie,Range:'bytes=0-15'}});assert.equal(res.status,status,path);return res}
assert.equal((await (await get('/file/m/'+msg.id,206)).arrayBuffer()).byteLength,16)
await get('/api/updates?after=0',200)
await api('send',{room:'r',body:' '},400)
await api('send',{room:'r',file:file('MZ','a.exe')},400)
await api('send',{room:'r',file:file('junk','a.png')},400)
await api('next',{status:2},400)
await api('assign',{expert:'e1/ar'},400)
await api('sign',{cert:'c1',doc:doc.id,hash:'bad'},400)
for(const id of ['e3','e1/kr','c2','support']){
 await login(id);s=await api()
 assert(!s.requests.some(r=>r.id===6));assert(!s.messages.some(m=>m.room==='r6'))
 await get('/file/d/'+doc.id,404);await get('/file/m/'+msg.id,404)
 await api('send',{room:'r',body:'no'},400)
}
await login('e1')
await api('assign',{expert:'e3/ar',clear:'yes',basis:'no',section:'new',deadline:'2027-03-01'},400)
await api('report',{decision:'no',checked:'yes'},400)
await api('next',{status:2},400)
await login('c1')
const values={title:'Повтор',stage:'А',expertise:'А',executor:'e1'}
const a=await Promise.allSettled([api('create',values),api('create',values)])
assert.equal(a.filter(r=>r.status==='fulfilled').length,1)
console.log('NEGATIVE PASS')
await p.locator('[value="e1/ar"]').check();await p.locator('button').filter({hasText:'Войти с ЭЦП'}).click();await p.waitForSelector('nav')
await p.setViewportSize({width:1024,height:768});await p.locator('.item button').first().click()
await p.screenshot({path:process.env.QA+'/expert.png'})
console.log('tablet',await p.evaluate(()=>document.body.scrollWidth))
 await p.goto(url)
 await p.waitForSelector('nav')
 await p.getByText('Выйти',{exact:true}).click()
 await p.waitForSelector('.login')
 const click=s=>p.getByText(s,{exact:true}).first().click()
const field=k=>p.locator('[name="'+k+'"]').first()
const fill=async entries=>{for(const [k,v] of Object.entries(entries))await field(k).fill(v)}
p.on('dialog',d=>d.accept())
p.on('response',r=>{if(r.status()>=400)console.log('http',r.url(),r.status())})
const submit=async(op,n=0)=>{
 const wait=p.waitForResponse(r=>r.url()===url+'/api/'+op)
 const fresh=p.waitForResponse(r=>r.url()===url+'/api')
 await p.locator('form[data-op='+op+'] button').nth(n).click()
 const response=await wait
 if(!response.ok())throw Error(op+await response.text())
 await fresh;await p.waitForTimeout(130)
 console.log(op)
}
const enter=async id=>{
 if(await p.locator('nav').count())await submit('logout')
 await p.locator('[value="'+id+'"]').check()
 await submit('login')
}
const open=async id=>{await enter(id);await click('Реестр заявок');await p.locator('tr.open').first().click()}
for(const [role,entity,tax] of [['Заказчик','person','950114400051'],['Исполнитель','company','230240001122']]){
 await click('＋ Регистрация')
 await field('role').selectOption(role);await field('entity').selectOption(entity)
 await fill({tax,name:'Проверка',details:'Демо'})
 if(entity==='company')await fill({representative:'Директор'})
 await submit('register')
}
await enter('c1');await click('Реестр заявок');await click('＋ Новая заявка')
await fill({title:'Учебный проект',location:'Астана',designer:'Проект',stage:'РП',expertise:'Комплексная'})
await field('executor').selectOption('e1')
await submit('create')
const upload=async()=>{await field('file').setInputFiles(process.env.QA+'/plan.png');await submit('upload')}
await upload();await submit('next');await submit('sign')
await open('e1');await submit('sign');await submit('next')
await click('＋ Назначить эксперта')
await field('expert').selectOption('e1/ar')
await fill({section:'План',basis:'Приказ',deadline:'2027-02-11'})
await field('clear').check();await submit('assign')
await open('e1/ar')
await fill({body:'Проверьте размеры'});await submit('review')
const reply=async text=>{await field('body').fill(text);await submit('review')}
await reply('Прошу ответить')
await open('c1');await upload();await reply('Проверено')
await open('e1/ar');await reply('Принято');await reply('Закрыто')
await open('e1');await field('decision').fill('Согласовано');await field('checked').check()
await submit('report');await click('Просмотр');await p.waitForSelector('dialog');await click('Закрыть');await submit('sign');await submit('next')
await click('Техподдержка');await fill({subject:'Проверка'});await submit('ticket')
await field('file').setInputFiles(process.env.QA+'/movie.mp4');await submit('send')
const v=p.locator('video').first();await v.evaluate(v=>{v.muted=true;v.currentTime=1;return v.play()});await p.waitForTimeout(400);console.log('MP4',await v.evaluate(v=>v.currentTime))
await submit('logout');await click('Техподдержка · support');await field('password').fill('support-demo');await submit('login',1)
await p.locator('tr.open').first().click();await submit('resolve');await submit('resolve');await click('Журнал событий')
console.log('E2E PASS')
 assert.deepEqual(errors,[])
}finally{await b.close()}
})()