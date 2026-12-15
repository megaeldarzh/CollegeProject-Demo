const main=document.querySelector('main'),account=document.querySelector('#account')
const states=['Заявка','Подписание договора','В работе','АВР'],statuses=['Открыто','В работе','Закрыто']
let data,me,room='r',key=0,q='',status=''
const esc=x=>String(x??'').replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;')
// SQLite возвращает сохранённое UTC-время без суффикса часового пояса.
const date=x=>new Date(/Z$|[+-]\d\d:\d\d$/.test(x)?x:x+'Z').toLocaleString('ru-RU')
const demo='Учебная эмуляция ЭЦП для физических и юридических лиц. НУЦ РК и NCALayer не подключены. Подпись не имеет юридической силы.'
const person=id=>data.profiles.find(p=>p.id===id)||{name:'Техподдержка',role:'support'}
const who=id=>esc(person(id).name)
const input=(name,label)=>`<input required name="${name}" placeholder="${label}" aria-label="${label}">`
const form=(op,body,label)=>`<form data-op="${op}">${body}<button>${label}</button></form>`
const button=(op,label)=>form(op,'',label)
function go(type,n=0){room=type;key=n;render();window.scrollTo(0,0)}
function notice(message){
 const el=document.querySelector('#notice')
 el.textContent=message
 clearTimeout(notice.timer)
 notice.timer=setTimeout(()=>el.textContent='',6000)
}
async function reload(){
 try{
 const res=await fetch('/api',{cache:'no-store'})
 if(!res.ok)throw new Error()
 const next=await res.json()
 if(data?.id!==next.id){room='r';key=0;q=status=''}
 data=next
 me=person(data.id)
 if(me.role==='support'&&!['a','t'].includes(room))room='t'
 render()
 }catch{if(!main.innerHTML)main.innerHTML='<section>Сервис временно недоступен. <button onclick="reload()">Повторить</button></section>'
 notice('Не удалось загрузить данные. Обновите страницу.')}
}
document.addEventListener('invalid',e=>{
 const field=e.target
 field.setCustomValidity(field.name==='tax'?'Введите 12 цифр ИИН или БИН':
   field.type==='file'?'Выберите файл для загрузки':'Заполните это поле')
},true)
document.addEventListener('input',e=>e.target.setCustomValidity?.(''))
document.addEventListener('submit',async e=>{
 e.preventDefault()
 const f=e.target,op=f.dataset.op,b=new FormData(f)
 if([...f.querySelectorAll('input[required]:enabled')].some(el=>!el.value.trim()))return notice('Заполните все обязательные поля')
 if(op==='sign'&&!confirm(demo+'\n\nПодписать выбранную версию?\n'+me.certificate+'\nSHA-256 '+b.get('hash')))return
 b.set('room',room);b.set('key',key)
 const file=b.get('file')
 if(file&&!file.name)b.delete('file')
 if(file?.name&&!file.size)return notice('Выбран пустой файл')
 if(op==='send'&&!b.get('body').trim()&&!file?.name)return notice('Введите сообщение или выберите файл')
 if(file?.size>25000000)return notice('Максимум 25 МБ')
 const btn=f.querySelector('button');btn.disabled=true
 try{
 const res=await fetch('/api/'+op,{method:'POST',headers:{'X-KVE':'1'},body:b})
 if(!res.ok){
   const msg=res.headers.get('content-type')?.includes('application/json')?await res.json():null
   if(msg==='Войдите заново')await reload()
   return notice(typeof msg==='string'?msg:res.status===413?'Файл слишком большой':'Не удалось выполнить действие. Обновите страницу и повторите попытку.')
 }
 if(op==='register'){
   const result=await res.json()
   await reload()
   const cert=main.querySelector('input[value="'+result.user+'"]')
   cert.checked=true
   cert.scrollIntoView({block:'center'})
   cert.closest('label').insertAdjacentHTML('beforeend','<small>Профиль создан. Нажмите «Войти с ЭЦП».</small>')
   return
 }
 if(['ticket','create'].includes(op))key=(await res.json()).key
 if(['login','logout'].includes(op)){room='r';key=0;q=status=''}
 await reload()
 }catch{notice('Не удалось обновить данные')}finally{btn.disabled=false}
})
function registration(){
 return `<details><summary>＋ Регистрация</summary>
 <p>Используйте вымышленные данные. Демо-сертификаты видны всем посетителям и доступны без пароля.</p>
 ${form('register',`
 <select name="role" aria-label="Роль"><option>Заказчик</option><option>Исполнитель</option></select>
 <select name="entity" aria-label="Тип лица" onchange="entityChanged(this)">
 <option value="person">Физическое лицо</option><option value="company">Юридическое лицо</option></select>
 <input required name="name" maxlength="200" placeholder="ФИО">
 <input required name="tax" inputmode="numeric" pattern="[0-9]{12}" maxlength="12" placeholder="ИИН · 12 цифр">
 <input hidden disabled name="representative" maxlength="200" placeholder="Представитель или руководитель">
 <input required name="details" maxlength="500" placeholder="Реквизиты · адрес, счёт">
 `,'Зарегистрироваться')}
 </details><hr>`
}
function entityChanged(select){
 const company=select.value==='company', fields=select.form.elements
 fields.namedItem('name').placeholder=company?'Название организации':'ФИО'
 fields.tax.placeholder=(company?'БИН':'ИИН')+' · 12 цифр'
 fields.representative.hidden=fields.representative.disabled=!company
 fields.representative.required=company
}
function render(){
 account.innerHTML=''
 if(!data.id){
 main.innerHTML=`<section class="login"><small>КАБИНЕТ ЭКСПЕРТИЗЫ</small><h1>Вход по демо-ЭЦП</h1><p class="demo">${demo}</p>
  ${registration()}
  ${form('login',data.profiles.map((p,i)=>`<label><input type="radio" name="user" value="${p.id}" ${i?'':'checked'}> <b>${p.role}</b><br>${esc(p.certificate)}</label>`).join(''),'Войти с ЭЦП')}
 <hr><details><summary>Техподдержка · support</summary>${form('login','<input type="hidden" name="user" value="support"><input type="password" name="password" autocomplete="current-password" placeholder="Пароль" required>','Войти')}</details></section>`;return
 }
 account.innerHTML=`<div class="row">${me.role} · ${who(data.id)} ${button('logout','Выйти')}</div>`
 const sections=data.id==='support'?{t:'Техподдержка',a:'Журнал событий'}:
   {r:'Реестр заявок',c:'Заказчики',e:'Исполнители',t:'Техподдержка',p:'Моя карточка'}
 main.innerHTML='<nav>'+Object.entries(sections).map(([id,title])=>
   `<button class="${room===id?'active':''}" onclick="go('${id}')">${title}</button>`).join('')+
   '<button class="refresh" onclick="reload()">↻ Обновить</button></nav>'
 if(room==='a'){
   main.innerHTML+='<h1>Журнал событий</h1><small>Последние 100 событий · местное время</small>'+
    table(['Дата и время','Участник','Действие','Объект'],data.audit.map(a=>
    `<tr><td>${date(a.at)}</td><td>${who(a.actor)}</td><td>${esc(a.action)}</td><td>${esc(a.target)}</td></tr>`),'Событий пока нет')
   return
 }
 if(room==='c'||room==='e'){
   const role=room==='c'?'Заказчик':'Исполнитель'
   main.innerHTML+='<h1>'+sections[room]+'</h1>'+table(['Участник','Тип лица','ИИН / БИН','Представитель'],
   data.profiles.filter(p=>p.role===role).map(p=>`<tr><td><b>${esc(p.name)}</b></td><td>${p.representative?'Юридическое':'Физическое'}</td><td>${esc(p.tax)}</td><td>${esc(p.representative||'—')}</td></tr>`),'Участников пока нет')
   return
 }
 if(room==='p'){main.innerHTML+='<h1>Моя карточка</h1>'+card(data.id);return}
 if(key){detail();return}
 if(room==='t'){
 main.innerHTML+='<h1>Обращения</h1>'+(data.id==='support'?'':'<section>'+form('ticket',input('subject','Опишите проблему'),'Создать обращение')+'</section>')+
 (data.tickets.map(t=>`<article onclick="go('t',${t.id})">${badge(statuses[t.status],[0,2,3][t.status])} № ${t.id} · ${who(t.owner)}<h2>${esc(t.subject)}</h2></article>`).join('')||'<p>Обращений пока нет</p>');return
 }
 main.innerHTML+=`<h1>Реестр заявок</h1>${me.role==='Заказчик'?`<section><details ${data.requests.length?'':'open'}><summary>＋ Новая заявка</summary><br>${form('create',input('title','Название объекта')+input('stage','Стадия')+input('expertise','Вид экспертизы')+'<select name="executor">'+data.profiles.filter(p=>p.role==='Исполнитель').map(p=>`<option value="${p.id}">${who(p.id)}</option>`).join('')+'</select>','Подать')}</details></section>`:''}
 <div class="row"><input value="${esc(q)}" placeholder="Номер, ИИН / БИН, объект или участник" oninput="q=this.value;list()"><select onchange="status=this.value;list()"><option value="">Все статусы</option>${states.map((s,i)=>`<option value="${i}" ${status==i&&status!==''?'selected':''}>${s}</option>`).join('')}</select></div><div id="list"></div>`
 list()
}
function table(head,rows,empty){
 return rows.length?`<div class="sheet"><table><thead><tr>${head.map(h=>'<th>'+h+'</th>').join('')}</tr></thead><tbody>${rows.join('')}</tbody></table></div>`:`<section class="empty">${empty}</section>`
}
const badge=(text,n)=>`<em class="s${n}">${text}</em>`
function list(){
 const rows=data.requests.filter(r=>(status===''||r.status==status)&&
   [r.number,r.title,states[r.status],person(r.customer).certificate,person(r.executor).certificate]
   .join(' ').toLowerCase().includes(q.trim().toLowerCase()))
 document.querySelector('#list').innerHTML=table(['Номер и дата','Объект','Заказчик','Исполнитель','Статус'],
 rows.map(r=>`<tr class="open" onclick="go('r',${r.id})"><td><button class="link">${r.number}</button><small>${date(r.created)}</small></td>
 <td><b>${esc(r.title)}</b><small>${esc(r.stage)}</small></td><td>${who(r.customer)}</td><td>${who(r.executor)}</td><td>${badge(states[r.status],r.status)}</td></tr>`),
 data.requests.length?'Совпадений нет. Измените запрос или статус.':'Заявок пока нет')
}
function card(id){
 const c=data.cards.find(x=>x.id===id)
 return `<section><small>${c.role}</small><b>${esc(c.name)}</b><br>${c.representative?'БИН':'ИИН'} ${esc(c.tax)}
 ${c.representative?'<br>Представитель — '+esc(c.representative):''}<hr><small>Реквизиты</small>${esc(c.details)}</section>`
}
function detail(){
 let closed=false
 if(room==='t'){
 const t=data.tickets.find(x=>x.id===key)
 closed=t.status===2
 main.innerHTML+=`<section>${badge(statuses[t.status],[0,2,3][t.status])}<h2>№ ${key} · ${esc(t.subject)}</h2>${who(t.owner)} → support${!closed&&data.id==='support'?button('resolve',t.status?'Закрыть':'Взять в работу'):''}</section>`
 }else{
 const r=data.requests.find(x=>x.id===key)
 main.innerHTML+=`<section><small>${r.number} · ${date(r.created)}</small><h1>${esc(r.title)}</h1>${esc(r.stage)} · ${esc(r.expertise)}<hr>
 <div class="row">${states.map((s,i)=>i===r.status?badge(s,i):esc(s)).join(' → ')}</div>
 <p>${data.history.filter(h=>h.requestId===key).map(h=>`<small>${date(h.at)} · ${states[h.status]} · ${who(h.actor)}</small>`).join('')}</p>
 ${r.status<3?form('next',`<input type="hidden" name="status" value="${r.status}">`,['Сформировать договор','Начать работу','Сформировать АВР'][r.status]):''}</section>
 <div class="grid">${card(r.customer)}${card(r.executor)}</div>
 <section><h2>Документы</h2>${form('upload','<select name="kind">'+data.types.map(x=>'<option>'+esc(x)+'</option>').join('')+'</select><input required type="file" name="file">','Добавить версию')}
 <p class="demo">${demo}</p>
 ${data.documents.filter(d=>d.requestId===key).sort((a,b)=>b.id-a.id).map(doc).join('')||'<p>Документов пока нет. Выберите тип и прикрепите файл до 25 МБ.</p>'}</section>`
 }
 main.innerHTML+=`<section><h2>Переписка</h2><div id="log"></div>${closed?'Обращение закрыто':form('send','<input name="body" placeholder="Сообщение"><input type="file" name="file">','Отправить')}</section>`
 chat()
}
function doc(d){
 const sig=data.signatures.filter(s=>s.documentId===d.id)
 const size=d.info?.size??d.size
 const fields=[['Автор',d.info?who(d.info.author):'Нет данных'],['Загружено',d.info?date(d.info.uploadedAt):'Нет данных'],
 ['Размер',size==null?'—':size.toLocaleString('ru')+' Б'],['Формат',esc((d.info?.format??d.format).slice(1).toUpperCase()||'Без расширения')]]
 return `<div class="document"><div class="row"><b class="grow">${esc(d.kind)} · Версия ${d.version}</b>
 ${badge(['Без ЭЦП','ЭЦП · 1 из 2','ЭЦП · обе стороны'][sig.length],sig.length===2?3:sig.length)}</div>
 <p>${esc(d.name)}</p>
 <div class="facts">${fields.map(([k,v])=>`<div><small>${k}</small>${v}</div>`).join('')}</div>
 <p class="hash">SHA-256 <code>${d.hash}</code></p>
 ${d.valid?`<a target="_blank" rel="noopener" href="/file/d/${d.id}">Открыть</a> · <a href="/file/d/${d.id}?download=true">Скачать</a>`:'<strong>Файл отсутствует или изменён. Подписание заблокировано.</strong>'}
 ${sig.map(s=>`<details><summary>✓ ${who(s.actor)} · ${date(s.at)}</summary>${esc(s.certificate)}<br>${s.provider} · <code>${s.digest}</code></details>`).join('')}
 ${!d.valid||sig.some(s=>s.actor===data.id)?'':form('sign',`<input type="hidden" name="doc" value="${d.id}"><input type="hidden" name="hash" value="${d.hash}"><select name="cert"><option value="${data.id}">${esc(me.certificate)}</option></select>`,'Подписать ЭЦП')}</div>`
}
function chat(){
 const log=document.querySelector('#log')
 const messages=data.messages.filter(m=>m.room===room+key)
 const last=Number(log.dataset.last||0)
 if(!messages.length){log.innerHTML='<p>Здесь пока нет сообщений</p>';return}
 if(!last)log.innerHTML=''
 const added=messages.filter(m=>m.id>last)
 if(!added.length)return
 log.dataset.last=messages.at(-1).id
 log.insertAdjacentHTML('beforeend',added.map(m=>{
 const url='/file/m/'+m.id
 const media=!m.available?'':/\.(gif|png|jpe?g|webp)$/i.test(m.name)?`<img alt="Изображение из чата" src="${url}" onerror="this.hidden=true">`:/\.(mp4|webm)$/i.test(m.name)?`<video controls playsinline preload="metadata" src="${url}"></video>`:''
 return `<div class="bubble ${m.actor===data.id?'mine':''}"><small>${who(m.actor)} · ${date(m.at)}</small>${esc(m.body)}${media}${m.name?!m.available?'<small>Вложение недоступно</small>':`<br><a href="${url}?download=true">↓ ${esc(m.name)}</a>`:''}</div>`
 }).join(''))
 log.scrollTop=log.scrollHeight
}
setInterval(async()=>{
 if(!key||document.hidden)return
 const old=data
 let next
 try{const res=await fetch('/api');if(!res.ok)return;next=await res.json()}catch{return}
 if(data===old&&next.id!==old.id){key=0;room='r';return reload()}
 if(data===old&&next.id===old.id&&next.messages.length!==old.messages.length&&document.querySelector('#log')){data.messages=next.messages;chat()}
},4500)
reload()
