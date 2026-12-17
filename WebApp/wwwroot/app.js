const main=document.querySelector('main'),account=document.querySelector('#account')
const states=['Заявка','Подписание договора','В работе','АВР'],statuses=['Открыто','В работе','Закрыто']
let data,me,room='h',key=0,q='',status=''
const esc=x=>String(x??'').replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;')
// SQLite возвращает сохранённое UTC-время без суффикса часового пояса.
const date=x=>new Date(/Z$|[+-]\d\d:\d\d$/.test(x)?x:x+'Z').toLocaleString('ru-RU')
const demo='Имена музыкантов — учебные псевдонимы. Учебная эмуляция ЭЦП для физических и юридических лиц. НУЦ РК и NCALayer не подключены. Подпись не имеет юридической силы.'
const person=id=>data.profiles.find(p=>p.id===id)||{name:'Техподдержка',role:'support'}
const who=id=>esc(person(id).name)
const input=(name,label)=>`<input required name="${name}" placeholder="${label}" aria-label="${label}">`
const form=(op,body,label)=>`<form data-op="${op}">${body}<button>${label}</button></form>`
const button=(op,label)=>form(op,'',label)
function go(type,n=0){page=0;room=type;key=n;render();window.scrollTo(0,0)}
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
 if(data?.id!==next.id){room='h';key=0;q=status=''}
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
 const btn=f.querySelector('button'),caption=btn.textContent;btn.disabled=true;btn.textContent='Сохранение…'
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
 if(['login','logout'].includes(op)){room='h';key=0;q=status=''}
 await reload()
 }catch{notice('Не удалось обновить данные')}finally{btn.disabled=false;btn.textContent=caption}
})
function searchCert(value){
 const list=[...document.querySelectorAll('label:has(input[name=user])')]
 list.forEach(el=>el.hidden=!el.innerText.toLowerCase().includes(value.trim().toLowerCase())&&!el.textContent.toLowerCase().includes(value.trim().toLowerCase()))
 const selected=list.find(el=>!el.hidden)
 const button=document.querySelector('form:has([name=user][type=radio]) button')
 button.disabled=!selected
 button.textContent=selected?'Войти с ЭЦП':'Сертификаты не найдены'
 if(selected)selected.querySelector('input').checked=true
}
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
 document.body.classList.toggle('inside',!!data.id)
 account.innerHTML=''
 if(!data.id){
 main.innerHTML=`<section class="login"><small>КАБИНЕТ ЭКСПЕРТИЗЫ</small><h1>Вход по демо-ЭЦП</h1><p class="demo">${demo}</p>
  ${registration()}<input class="wide" placeholder="Поиск по имени, роли или организации" oninput="searchCert(this.value)">
  ${form('login',data.profiles.map((p,i)=>`<label><input type="radio" name="user" value="${p.id}" ${i?'':'checked'}> <b>${p.role}</b><br>${esc(p.certificate)}</label>`).join(''),'Войти с ЭЦП')}
 <hr><details><summary>Техподдержка · support</summary>${form('login','<input type="hidden" name="user" value="support"><input type="password" name="password" autocomplete="current-password" placeholder="Пароль" required>','Войти')}</details></section>`;return
 }
 account.innerHTML=`<div class="row">${me.role} · ${who(data.id)} ${button('logout','Выйти')}</div>`
 const sections=data.id==='support'?{t:'Техподдержка',a:'Журнал событий'}:
   {h:isExpert()?'Кабинет эксперта':'Обзор',r:'Реестр заявок',d:'Документы',c:'Заказчики',e:'Исполнители',t:'Техподдержка',p:'Моя карточка'}
 main.innerHTML='<nav>'+Object.entries(sections).map(([id,title])=>
   `<button class="${room===id?'active':''}" onclick="go('${id}')">${title}</button>`).join('')+
   '<button class="refresh" onclick="reload()">↻ Обновить</button></nav>'
 if(room==='h'){main.innerHTML+=dashboard();return}
 if(room==='d'){
 main.innerHTML+='<h1>Документы</h1>'+filterTable('Поиск по заявке, названию, типу или дате')+table(['Заявка','Файл','Версия','ЭЦП'],data.documents.map(d=>`<tr><td>${openCase(d.requestId)}</td><td>${esc(d.kind)}<small>${esc(d.name)} · ${d.info?date(d.info.uploadedAt):'Архив'}</small></td><td>v${d.version}</td><td>${d.valid?data.signatures.filter(s=>s.documentId===d.id).length:'Файл изменён'}</td></tr>`),'Нет документов');return
 }
 if(room==='a'){
   main.innerHTML+='<h1>Журнал событий</h1><small>Последние 100 событий · местное время</small>'+filterTable('Поиск по журналу')+
    table(['Дата и время','Участник','Действие','Объект'],data.audit.map(a=>
    `<tr><td>${date(a.at)}</td><td>${who(a.actor)}</td><td>${esc(a.action)}</td><td>${esc(a.target)}</td></tr>`),'Событий пока нет')
   return
 }
 if(room==='c'||room==='e'){
   const role=room==='c'?'Заказчик':'Исполнитель'
   main.innerHTML+='<h1>'+sections[room]+'</h1>'+filterTable('Название, ИИН или БИН')+table(['Участник','Тип лица','ИИН / БИН','Представитель','Связанные заявки'],
   data.profiles.filter(p=>p.role===role).map(p=>`<tr><td><b>${esc(p.name)}</b></td><td>${p.representative?'Юридическое':'Физическое'}</td><td>${esc(p.tax)}</td><td>${esc(p.representative||'—')}</td><td>${data.requests.filter(r=>[r.customer,r.executor].includes(p.id)).map(r=>openCase(r.id)).join(' ')||'—'}</td></tr>`),'Участников пока нет')
   return
 }
 if(room==='p'){main.innerHTML+='<h1>Моя карточка</h1>'+card(data.id);return}
 if(key){detail();return}
 if(room==='t'){
 main.innerHTML+='<h1>Обращения</h1>'+(data.id==='support'?'':'<section>'+form('ticket','<select name="category"><option>Документы</option><option>ЭЦП</option><option>Доступ</option><option>Другое</option></select>'+input('subject','Опишите проблему'),'Создать обращение')+'</section>')+
 filterTable('Номер, тема, категория, статус или участник')+table(['Обращение','Тема','Заявитель','Статус'],data.tickets.map(t=>`<tr class="open" onclick="go('t',${t.id})"><td><button class="link">SUP-${t.id}</button> ${marker('t'+t.id)}</td><td>${esc(t.subject)}<small>${esc(category(t))}</small></td><td>${who(t.owner)}</td><td>${badge(statuses[t.status],[0,2,3][t.status])}</td></tr>`),'Обращений пока нет');return
 }
 main.innerHTML+=`<h1>Реестр заявок</h1>${me.role==='Заказчик'?`<section><details ${data.requests.length?'':'open'}><summary>＋ Новая заявка</summary><br>${form('create',input('title','Название объекта')+input('location','Местоположение')+input('designer','Проектировщик')+input('stage','Стадия')+input('expertise','Вид экспертизы')+'<select name="executor">'+data.profiles.filter(p=>p.role==='Исполнитель').map(p=>`<option value="${p.id}">${who(p.id)}</option>`).join('')+'</select>','Подать')}</details></section>`:''}
 <div class="row"><input value="${esc(q)}" placeholder="Номер, ИИН / БИН, объект или участник" oninput="q=this.value;page=0;list()"><select onchange="status=this.value;page=0;list()"><option value="">Все статусы</option>${states.map((s,i)=>`<option value="${i}" ${status==i&&status!==''?'selected':''}>${s}</option>`).join('')}</select><input type="date" value="${day}" aria-label="Дата подачи" onchange="day=this.value;page=0;list()"><select onchange="sortBy=this.value;page=0;list()"><option value="new">Сначала новые</option><option value="old" ${sortBy==='old'?'selected':''}>Сначала ранние</option><option value="title" ${sortBy==='title'?'selected':''}>По объекту</option></select></div><div id="list"></div>`
 list()
}
function table(head,rows,empty){
 return rows.length?`<div class="sheet"><table><thead><tr>${head.map(h=>'<th>'+h+'</th>').join('')}</tr></thead><tbody>${rows.join('')}</tbody></table></div>`:`<section class="empty">${empty}</section>`
}
const badge=(text,n)=>`<em class="s${n}">${text}</em>`
function list(){
 const rows=data.requests.filter(r=>(status===''||r.status==status)&&
   (!day||new Date(r.created).toLocaleDateString("sv-SE")===day)&&[r.number,r.title,date(r.created),...data.documents.filter(d=>d.requestId===r.id).map(d=>d.kind+" "+d.name),states[r.status],person(r.customer).certificate,person(r.executor).certificate]
   .join(' ').toLowerCase().includes(q.trim().toLowerCase()))
 if(sortBy==='old')rows.reverse()
 if(sortBy==='title')rows.sort((a,b)=>a.title.localeCompare(b.title,'ru'))
 if(page*10>=rows.length)page=0
 document.querySelector('#list').innerHTML=table(['Номер и дата','Объект','Заказчик','Исполнитель','Статус'],
 rows.slice(page*10,page*10+10).map(r=>`<tr class="open" onclick="go('r',${r.id})"><td><button class="link">${r.number}</button> ${marker("r"+r.id)}<small>${date(r.created)}</small></td>
 <td><b>${esc(r.title)}</b><small>${esc(r.stage)}</small></td><td>${who(r.customer)}</td><td>${who(r.executor)}</td><td>${badge(states[r.status],r.status)}</td></tr>`),
 data.requests.length?'Совпадений нет. Измените запрос или статус.':'Заявок пока нет')+(rows.length>10?`<button ${page?'':'disabled'} onclick="pageStep(-1)">Назад</button> ${page+1} / ${Math.ceil(rows.length/10)} <button ${(page+1)*10>=rows.length?'disabled':''} onclick="pageStep(1)">Далее</button>`:'')
}
function card(id){
 const c=data.cards.find(x=>x.id===id)
 return `<section><small>${c.role}</small><b>${esc(c.name)}</b><br>${c.role==='Эксперт'?'Код организации ·':c.representative?'БИН':'ИИН'} ${esc(c.tax)}
 ${c.representative?'<br>Представитель — '+esc(c.representative):''}<hr><small>Реквизиты</small>${esc(c.details)}</section>`
}
function detail(){
 let closed=false
 if(room==='t'){
 const t=data.tickets.find(x=>x.id===key)
 closed=t.status===2
 main.innerHTML+=`<section>${badge(statuses[t.status],[0,2,3][t.status])}<h2>SUP-${key} · ${esc(t.subject)}</h2>${who(t.owner)} · ${esc(category(t))} · ${t.status?"Ответственный — support":"Ожидает назначения"}${!closed&&data.id==='support'?button('resolve',t.status?'Закрыть':'Взять в работу'):''}</section>`
 }else{
 const r=data.requests.find(x=>x.id===key),project=data.projects.find(x=>x.requestId===key),locked=r.status===3||data.documents.some(d=>d.requestId===key&&d.kind===report)
 main.innerHTML+=`<section><small>${r.number} · ${date(r.created)}</small><h1>${esc(r.title)}</h1>${esc(r.stage)} · ${esc(r.expertise)}<small>${[project?.location,project?.designer].filter(Boolean).map(esc).join(" · ")}</small><hr>
 <div class="row">${states.map((s,i)=>i===r.status?badge(s,i):esc(s)).join(' → ')}</div>
 <p>${data.history.filter(h=>h.requestId===key).map(h=>`<small>${date(h.at)} · ${states[h.status]} · ${who(h.actor)}</small>`).join('')}</p>
 ${!isExpert()&&(r.status===0||data.id===r.executor)&&r.status<3?form('next',`<input type="hidden" name="status" value="${r.status}">`,['Сформировать договор','Начать работу','Сформировать АВР'][r.status]):''}</section>
 <div class="grid">${isExpert()?who(r.customer)+" → "+who(r.executor):card(r.customer)+card(r.executor)}</div>
 ${reviewPanel(r)}<section><h2>Документы</h2>${isExpert()||locked?"":form('upload','<select name="kind">'+data.types.map(x=>'<option>'+esc(x)+'</option>').join('')+'</select><input required type="file" name="file">','Добавить версию')}
 <p class="demo">${demo}</p>
 ${data.documents.filter(d=>d.requestId===key).sort((a,b)=>b.id-a.id).map(doc).join('')||'<p>Документов пока нет. Выберите тип и прикрепите файл до 25 МБ.</p>'}</section>`
 }
 if(room==="r"&&isExpert())return
 main.innerHTML+=`<section><h2>Переписка</h2><div id="log"></div>${closed?'Обращение закрыто':form('send','<input name="body" placeholder="Сообщение"><input type="file" name="file">','Отправить')}</section>`
 chat()
}
function doc(d){
 const sig=data.signatures.filter(s=>s.documentId===d.id)
 const size=d.info?.size??d.size
 const fields=[['Автор',d.info?who(d.info.author):'Нет данных'],['Загружено',d.info?date(d.info.uploadedAt):'Нет данных'],
 ['Размер',size==null?'—':size.toLocaleString('ru')+' Б'],['Формат',esc((d.info?.format??d.format).slice(1).toUpperCase()||'Без расширения')]]
 return `<div class="document"><div class="row"><b class="grow">${esc(d.kind)} · Версия ${d.version}</b>
 ${badge(d.kind===report&&sig.length?'ЭЦП руководителя':['Без ЭЦП','ЭЦП · 1 из 2','ЭЦП · обе стороны'][sig.length],sig.length===2?3:sig.length)}</div>
 <p>${esc(d.name)}</p>
 <div class="facts">${fields.map(([k,v])=>`<div><small>${k}</small>${v}</div>`).join('')}</div>
 <p class="hash">SHA-256 <code>${d.hash}</code></p>
 ${d.valid?`${/\.txt$/i.test(d.name)?`<button class="link" onclick="preview(${d.id})">Просмотр</button> · `:/\.(pdf|jpg|jpeg|png|gif|webp|webm|mp4)$/i.test(d.name)?`<a target="_blank" rel="noopener" href="/file/d/${d.id}">Открыть</a> · `:""}<a href="/file/d/${d.id}?download=true">Скачать</a>`:'<strong>Файл отсутствует или изменён. Подписание заблокировано.</strong>'}
 ${sig.map(s=>`<details><summary>✓ ${who(s.actor)} · ${date(s.at)}</summary>${esc(s.certificate)}<br>${s.provider} · <code>${s.digest}</code></details>`).join('')}
 ${isExpert()||d.kind===report&&me.role!=='Исполнитель'||!d.valid||sig.some(s=>s.actor===data.id)?'':form('sign',`<input type="hidden" name="doc" value="${d.id}"><input type="hidden" name="hash" value="${d.hash}"><select name="cert"><option value="${data.id}">${esc(me.certificate)}</option></select>`,'Подписать ЭЦП')}</div>`
}
function chat(){
 const log=document.querySelector('#log')
 const bottom=log.scrollHeight-log.scrollTop-log.clientHeight<50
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
 if(bottom)log.scrollTop=log.scrollHeight
 log.onscroll=()=>markRead(log);markRead(log)
}
async function preview(id){
 const dialog=document.createElement('dialog')
 dialog.innerHTML='<button onclick="this.closest(\'dialog\').close()">Закрыть</button><pre>Загрузка…</pre>'
 document.body.append(dialog)
 dialog.onclose=()=>dialog.remove()
 dialog.showModal()
 try{
 const res=await fetch('/file/d/'+id)
 dialog.querySelector('pre').textContent=res.ok?(await res.text()).slice(0,50000):'Документ изменён или недоступен'
 }catch{dialog.querySelector('pre').textContent='Проверьте соединение'}
}
const report='Экспертное заключение'
const steps=['Подготовлено','Направлено','Ответ получен','Принято','Не принято','Закрыто']
const hidden=(k,v)=>`<input type="hidden" name="${k}" value="${v}">`
const isExpert=()=>me.role==='Эксперт'
const openCase=id=>`<button class="link" onclick="go('r',${id})">${data.requests.find(r=>r.id===id).number}</button>`
const unread=code=>data.messages.filter(m=>m.room===code&&m.actor!==data.id&&m.id>(data.receipts.find(x=>x.room===code)?.last||0)).length
const marker=code=>`<i data-room="${code}">${unread(code)||''}</i>`
const category=t=>data.categories.find(c=>c.ticketId===t.id)?.label||'Общее'
const due=a=>new Date(a.deadline+'T23:59:59')<new Date()&&data.requests.find(r=>r.id===a.requestId)?.status===2
function dashboard(){
 const total=data.requests.length
 const count=i=>data.requests.filter(r=>r.status===i).length
 return `<h1>${isExpert()?'Кабинет эксперта':'Обзор работы'}</h1><div class="metrics">${states.map((s,i)=>`<button onclick="q='';status='${i}';go('r')">${s}<b>${count(i)}</b><progress value="${count(i)}" max="${total||1}"></progress></button>`).join('')}</div>
 <div class="grid"><section><h2>Последние заявки</h2>${data.requests.slice(0,5).map(r=>`<div class="item">${openCase(r.id)} ${marker('r'+r.id)}<div>${esc(r.title)}</div>${badge(states[r.status],r.status)}</div>`).join('')||'Нет заявок'}<hr><button onclick="status=q='';go('r')">Перейти в реестр →</button></section>
 <section><h2>Сроки по разделам</h2>${data.allocations.filter(a=>data.requests.some(r=>r.id===a.requestId&&r.status===2)).sort((a,b)=>a.deadline.localeCompare(b.deadline)).map(a=>`<div class="item">${openCase(a.requestId)} · ${esc(a.section)}<small>${who(a.expert)}</small>${badge(a.deadline,due(a)?1:2)} ${due(a)?'Срок истёк':''}</div>`).join('')||'Нет активных назначений'}<hr>Документов · ${data.documents.length}<br>Разделов · ${data.allocations.length}<br>Закрыто замечаний · ${data.reviews.filter(f=>f.state===5).length}</section></div>`
}
function filterTable(placeholder){
 return `<input class="wide" placeholder="${placeholder}" oninput="document.querySelectorAll('tbody tr').forEach(tr=>tr.hidden=!tr.textContent.toLowerCase().includes(this.value.trim().toLowerCase()))">`
}
function reviewPanel(r){
 if(r.status<2)return ''
 const docs=data.documents.filter(d=>d.requestId===r.id)
 const materials=docs.filter(d=>!['АВР','Договор',report].includes(d.kind))
 const open=r.status===2&&!docs.some(d=>d.kind===report)
 const leader=r.executor===data.id&&open
 const team=data.allocations.filter(a=>a.requestId===r.id)
 const options=materials.filter(d=>!materials.some(m=>m.kind===d.kind&&m.version>d.version)).map(d=>`<option value="${d.id}">${esc(d.kind)} · v${d.version}</option>`).join('')
 function thread(f,a){
   const chain=[f,...data.reviews.filter(x=>x.parent===f.id)]
   const last=chain.at(-1),original=materials.find(d=>d.id===f.documentId)
   const latest=materials.filter(d=>d.kind===original.kind).sort((a,b)=>b.version-a.version)[0]
   const actions=last.state===2&&latest.id!==last.documentId?[4]:[[1],[2],[3,4],[5],[2],[]][last.state]
   const permitted=actions.filter(n=>open&&(n===2?r.customer:a.expert)===data.id)
   return `<div class="document"><b>Замечание № ${f.id} · ${esc(original.kind)}</b>
   ${chain.map(x=>`<div class="item">${badge(steps[x.state],x.state===5?3:2)} v${materials.find(d=>d.id===x.documentId).version} · ${who(x.actor)}<small>${date(x.at)}</small>${esc(x.body)}</div>`).join('')}
   ${permitted.length?form('review',hidden('parent',f.id)+hidden('allocation',a.id)+hidden('doc',latest.id)+
   '<select name="state">'+permitted.map(n=>`<option value="${n}">${['','Направить','Ответить','Принять','Вернуть на доработку','Закрыть'][n]}</option>`).join('')+'</select>'+input('body','Комментарий к версии '+latest.version),'Подтвердить'):''}</div>`
 }
 return `<section><h2>Экспертное рассмотрение</h2>
 ${leader?`<details><summary>＋ Назначить эксперта</summary>${form('assign','<select name="expert">'+data.profiles.filter(p=>p.id.startsWith(data.id+'/')).map(p=>`<option value="${p.id}">${who(p.id)}</option>`).join('')+'</select>'+input('section','Раздел проекта')+input('basis','Основание назначения')+'<label>Срок <input type="date" name="deadline" required></label><label><input type="checkbox" name="clear" value="yes" required> Конфликт интересов отсутствует</label>','Назначить')}</details>`:''}
 ${team.map(a=>`<hr><b>${esc(a.section)}</b> · ${who(a.expert)} · ${badge(a.deadline,due(a)?1:2)}<small>Основание — ${esc(a.basis)}</small>
 ${data.reviews.filter(f=>f.allocationId===a.id&&!f.parent).map(f=>thread(f,a)).join('')}
 ${open&&a.expert===data.id&&options?form('review',hidden('allocation',a.id)+hidden('state',0)+'<select name="doc">'+options+'</select><textarea name="body" required placeholder="Лист, суть замечания, основание и срок ответа"></textarea>','Подготовить замечание'):''}`).join('')||'<p>Разделы пока не назначены.</p>'}
 ${leader&&team.length?'<hr>'+form('report','<textarea required name="decision" placeholder="Сводное решение руководителя"></textarea><label><input type="checkbox" required name="checked" value="yes"> Все разделы проверены. Закрыть приём версий</label>','Выпустить заключение'):''}</section>`
}
let page=0,sortBy='new',day=''
function pageStep(n){page+=n;list()}
async function poll(){
 if(!data?.id||document.hidden)return
 const old=data
 try{
 const res=await fetch('/api/updates?after='+(old.messages.at(-1)?.id||0))
 if(res.status===401)return reload()
 if(!res.ok)return
 const {actor,items}=await res.json()
 if(data!==old)return
 if(actor!==old.id)return reload()
 if(items.length){
 old.messages.push(...items.filter(m=>m.id>(old.messages.at(-1)?.id||0)))
 if(document.querySelector('#log'))chat()
 refreshCounts()
 }
 }catch{notice('Связь прервана. Повторяем подключение…')}
}
function refreshCounts(){document.querySelectorAll('[data-room]').forEach(i=>i.textContent=unread(i.dataset.room)||'')}
async function markRead(log){
 if(document.hidden||log.scrollTop+log.clientHeight+30<log.scrollHeight||!unread(room+key))return
 const code=room+key,last=Number(log.dataset.last),old=data
 try{
 const res=await fetch('/api/seen',{method:'POST',headers:{'X-KVE':'1'},body:new URLSearchParams({room,key,last})})
 if(res.ok&&old===data){data.receipts=[...data.receipts.filter(x=>x.room!==code),{room:code,last}];refreshCounts()}
 }catch{}
}
setInterval(poll,5000)
reload()