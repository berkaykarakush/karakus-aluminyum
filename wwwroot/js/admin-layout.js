// Yönetim panelinin bütün ekranlarında çalışan ortak davranışlar.
document.querySelectorAll('input[type=file][data-image-preview]').forEach(function(input){input.addEventListener('change',function(){const target=document.getElementById(input.dataset.imagePreview);if(!target||!input.files||!input.files[0])return;const reader=new FileReader();reader.onload=e=>{target.src=e.target.result;target.hidden=false};reader.readAsDataURL(input.files[0]);});});
// Sayfa düzeni (bütün ekranlarda aynı kurallar):
(function(){
  const content=document.querySelector('.admin-content');if(!content)return;
  const h1=content.querySelector('h1');
  const header=h1?(h1.closest('.admin-actions,.admin-page-heading')||h1):null;
  // 1) Bildirim, bölüm adı ile başlığın arasında değil başlığın altında görünür.
  const notice=content.querySelector(':scope > .notice');
  if(notice&&header){header.after(notice);}
  // 2) Başlıkta çok düğme varsa ilk ana düğme kalır, diğerleri "Diğer" menüsüne girer.
  const bar=header&&(header.classList.contains('admin-actions')?header:header.querySelector(':scope > .admin-actions'));
  if(bar){
    // Zaten bölüm sekmelerinde duran sayfalara giden düğmeler başlıkta yinelenmez.
    const inNav=new Set(Array.from(document.querySelectorAll('.admin-local a')).map(a=>a.getAttribute('href')));
    bar.querySelectorAll(':scope > a.admin-btn:not([data-print-item])').forEach(a=>{if(inNav.has(a.getAttribute('href')))a.remove();});
    // Yazdırma: data-print-item işaretli çıktılar "Diğer" menüsüne girmez; başlığın sağında her zaman görünen
    // yazıcı simgeli "Yazdır" düğmesinde toplanır. Tek çıktı varsa düğmenin kendisi, birden çoksa açılır liste olur.
    const prints=Array.from(bar.querySelectorAll(':scope > [data-print-item]'));
    if(prints.length){
      const icon=document.getElementById('print-icon-tpl').innerHTML;
      const date=bar.querySelector(':scope > .print-date');
      const group=document.createElement('div');group.className='ui-print';
      if(prints.length===1){
        const b=prints[0];b.className='admin-btn ui-print__btn';
        b.innerHTML=icon+'<span>Yazdır</span>'+(/yazd[ıi]r|pdf/i.test(b.textContent)?'':'<small>'+b.textContent.trim()+'</small>');
        b.title=b.title||'Yazdır veya PDF olarak kaydet';
        group.appendChild(b);
      }else{
        const menu=document.createElement('details');menu.className='ui-menu ui-print__menu';
        menu.innerHTML='<summary class="admin-btn ui-print__btn">'+icon+'<span>Yazdır</span></summary><div class="ui-menu__list"><div class="ui-menu__head">Yazdır / PDF</div></div>';
        const list=menu.lastChild;
        prints.forEach(b=>{b.className='ui-menu__btn';b.innerHTML='<strong>'+b.innerHTML+'</strong>';list.appendChild(b);});
        // Menüden seçilen çıktı yazdırma başlatınca menü kapanır.
        list.addEventListener('click',()=>menu.removeAttribute('open'));
        group.appendChild(menu);
      }
      if(date)group.prepend(date);
      bar.appendChild(group);
    }
    // Başlıkta tek ana (mavi) düğme olur; ikinci ve sonrakiler ikincil görünür.
    Array.from(bar.querySelectorAll(':scope > a.admin-btn, :scope > button.admin-btn, :scope > form > .admin-btn')).filter(b=>!b.matches('.ui-print__btn,.admin-btn--secondary,.admin-btn--danger,.admin-btn--success,.admin-btn--ghost')).slice(1).forEach(b=>b.classList.add('admin-btn--secondary'));
    const items=Array.from(bar.children).filter(el=>el!==h1&&!el.matches('.ui-print')&&(el.matches('a.admin-btn,button.admin-btn')||(el.matches('form')&&el.querySelector('.admin-btn'))));
    if(items.length>=3){
      const isPrimary=el=>{const b=el.matches('.admin-btn')?el:el.querySelector('.admin-btn');return !b.classList.contains('admin-btn--secondary')&&!b.classList.contains('admin-btn--danger');};
      const keep=items.find(isPrimary)||items[0];
      const menu=document.createElement('details');menu.className='ui-menu';
      menu.innerHTML='<summary class="admin-btn admin-btn--secondary">Diğer</summary><div class="ui-menu__list"></div>';
      const list=menu.lastChild;
      items.filter(el=>el!==keep).forEach(el=>{
        const b=el.matches('.admin-btn')?el:el.querySelector('.admin-btn');
        const danger=b.classList.contains('admin-btn--danger');
        b.className='ui-menu__btn'+(danger?' ac-out':'');
        if(el.tagName==='A'){el.className='';el.innerHTML='<strong>'+el.innerHTML+'</strong>';}
        else{b.innerHTML='<strong>'+b.innerHTML+'</strong>';}
        if(danger&&!list.querySelector('hr'))list.appendChild(document.createElement('hr'));
        list.appendChild(el);
      });
      // Tehlikeli işlemler (sil, iptal) menünün sonunda durur.
      Array.from(list.children).filter(el=>el.querySelector('.ac-out')||el.classList.contains('ac-out')).forEach(el=>list.appendChild(el));
      bar.insertBefore(menu,keep.nextSibling);
      bar.insertBefore(keep,menu);
    }
  }
  // 3) Uzun açıklamalar başlığın yanındaki ⓘ düğmesinin arkasında durur; tıklanınca açılır.
  const explain=(title,p)=>{
    if(!title||!p||p.tagName!=='P'||p.id||p.matches('.notice,.ui-empty,.or-lead')||p.querySelector('form,button,input'))return;
    if(p.textContent.trim().length<=90)return;
    const b=document.createElement('button');b.type='button';b.className='ui-info';b.textContent='i';
    b.setAttribute('aria-label','Açıklama');b.setAttribute('aria-expanded','false');b.title='Açıklama';
    p.classList.add('ui-info__text');p.hidden=true;
    b.addEventListener('click',()=>{p.hidden=!p.hidden;b.setAttribute('aria-expanded',String(!p.hidden));});
    title.appendChild(b);
  };
  if(header){
    // Açıklama başlığın hemen altında, rapor özetinden sonra veya ilk kartın başında olabilir.
    let next=header.nextElementSibling;while(next&&next.matches('.notice,.module-summary,link'))next=next.nextElementSibling;
    if(next&&next.matches('.admin-panel')&&next.firstElementChild&&next.firstElementChild.matches('p.admin-muted'))next=next.firstElementChild;
    explain(h1,next);
  }
  content.querySelectorAll('.admin-panel h2,.admin-panel h3,.doc-card h2').forEach(t=>{const p=(t.parentElement.matches('.admin-actions,.ac-panel-head')?t.parentElement:t).nextElementSibling;if(p&&p.matches('.admin-muted,.admin-hint'))explain(t,p);});
  // 4) Para ve sayı sütunları sağa yaslanır (bütün tablolar).
  const numeric=/^[-−+]?%?\s?[\d.]+(,\d+)?\s?(%|TL|TRY|USD|EUR|₺|m²|m|adet|Adet)?$/;
  document.querySelectorAll('.admin-content table.admin-table').forEach(table=>{
    const rows=Array.from(table.tBodies).flatMap(b=>Array.from(b.rows));if(!rows.length)return;
    const width=Math.max(...rows.map(r=>r.cells.length));
    for(let c=0;c<width;c++){
      const cells=rows.map(r=>r.cells[c]).filter(td=>td&&td.colSpan===1);
      const filled=cells.filter(td=>td.textContent.trim()!==''&&td.textContent.trim()!=='-');
      if(!filled.length||!filled.every(td=>{const t=td.textContent.trim().replace(/\s+/g,' ');return numeric.test(t)&&!/^\d{1,2}\.\d{1,2}\.\d{2,4}$/.test(t);}))continue;
      if(filled.every(td=>/^\d{1,3}$/.test(td.textContent.trim()))&&c===0)continue; // sıra no
      cells.forEach(td=>td.classList.add('num'));
      const th=table.tHead&&table.tHead.rows[0]&&table.tHead.rows[0].cells[c];if(th&&th.colSpan===1)th.classList.add('num');
    }
  });
  // 5) Süzgeç formlarında seçim değişince liste hemen yenilenir (Filtrele'ye basmak gerekmez).
  content.querySelectorAll('form[method=get i]').forEach(form=>{
    if(form.closest('.admin-topbar'))return;
    form.querySelectorAll('select,input[type=checkbox],input[type=date]').forEach(el=>el.addEventListener('change',()=>{if(form.requestSubmit)form.requestSubmit();else form.submit();}));
  });
  // Enter ile de çalışan süzgeç formunda ayrı "Filtrele / Ara" düğmesi yer kaplamaz (klavyeyle odaklanınca görünür).
  content.querySelectorAll('form[method=get i]').forEach(form=>{
    form.querySelectorAll('button:not([type=button])').forEach(b=>{if(/^(ara|filtrele|süz|uygula|göster)$/i.test(b.textContent.trim()))b.classList.add('ui-quiet-submit');});
  });
  // 6) Satır işlemleri: iki veya daha çok düğme ya da tek başına silme "⋯" menüsünde toplanır.
  let pop=null;
  const closePop=()=>{if(!pop)return;pop.list.hidden=true;pop.btn.setAttribute('aria-expanded','false');pop=null;};
  content.querySelectorAll('table.admin-table tbody tr').forEach(tr=>{
    if(tr.closest('form'))return;
    const td=tr.cells[tr.cells.length-1];if(!td||td.colSpan>1||tr.cells.length<2)return;
    const actions=Array.from(td.querySelectorAll('a.admin-btn,form'));
    if(!actions.length||td.querySelector('select,textarea,details,input:not([type=hidden]),button[type=button]'))return;
    // Düğmeler dışında metin veya bağlantı varsa hücreye dokunulmaz.
    if(td.textContent.replace(/\s+/g,'')!==actions.map(a=>a.textContent.replace(/\s+/g,'')).join(''))return;
    if(actions.some(a=>a.tagName==='FORM'&&a.querySelectorAll('button').length!==1))return;
    const danger=a=>!!(a.matches('.admin-btn--danger')||a.querySelector('.admin-btn--danger'));
    const open=actions.find(a=>a.tagName==='A'&&!danger(a)&&a.target!=='_blank');
    if(actions.length===1&&!danger(actions[0])){
      // Tek "Detay / Düzenle" düğmesi yerine satırın kendisi tıklanır, sonunda ok durur.
      if(!open||!/^(detay|düzenle|aç|görüntüle)$/i.test(open.textContent.trim()))return;
      open.className='ui-row__go';open.setAttribute('aria-label',open.textContent.trim()+': '+tr.cells[0].textContent.trim().slice(0,60));open.textContent='›';
      td.className='ui-row';tr.classList.add('is-link');
      tr.addEventListener('click',e=>{if(e.target.closest('a,button,input,label,select,summary,form')||String(getSelection()))return;open.click();});
      return;
    }
    const btn=document.createElement('button');btn.type='button';btn.className='ui-row__btn';btn.textContent='⋯';
    btn.setAttribute('aria-label','İşlemler: '+(tr.cells[0].textContent.trim().slice(0,60)||'kayıt'));btn.setAttribute('aria-expanded','false');
    const list=document.createElement('div');list.className='ui-menu__list ui-row__list';list.hidden=true;
    actions.sort((x,y)=>danger(x)-danger(y)).forEach(a=>{
      const isDanger=danger(a);const el=a.tagName==='A'?a:a.querySelector('button');
      el.className='ui-menu__btn'+(isDanger?' ac-out':'');el.innerHTML='<strong>'+el.innerHTML+'</strong>';
      list.appendChild(a);
    });
    td.textContent='';td.className='ui-row';td.append(btn,list);
    btn.addEventListener('click',e=>{
      e.stopPropagation();const was=pop&&pop.btn===btn;closePop();if(was)return;
      list.hidden=false;const r=btn.getBoundingClientRect();
      list.style.right=Math.max(8,document.documentElement.clientWidth-r.right)+'px';
      list.style.top=(r.bottom+list.offsetHeight+8>innerHeight?Math.max(8,r.top-list.offsetHeight-4):r.bottom+4)+'px';
      btn.setAttribute('aria-expanded','true');pop={btn,list};
    });
    // Satıra tıklamak kaydı açar (satırda ayrıca bağlantı varsa o bağlantı geçerlidir).
    const target=tr.querySelector('td a[href]:not(.ui-menu__btn):not([target])')||open;
    if(target){tr.classList.add('is-link');tr.addEventListener('click',e=>{if(e.target.closest('a,button,input,label,select,summary,form,.ui-row')||String(getSelection()))return;target.click();});}
  });
  document.addEventListener('click',e=>{if(pop&&!pop.list.contains(e.target))closePop();});
  addEventListener('scroll',closePop,true);addEventListener('resize',closePop);
  // "İşlem" sütun başlığı ekran okuyucuya kalır.
  content.querySelectorAll('table.admin-table').forEach(t=>{const th=t.tHead&&t.tHead.rows[0]&&t.tHead.rows[0].cells;const last=th&&th[th.length-1];if(last&&/^işlem(ler)?$/i.test(last.textContent.trim().toLocaleLowerCase('tr')))last.innerHTML='<span class="u-sr">İşlem</span>';});
  // Sıfır olan sekme sayaçları gösterilmez.
  content.querySelectorAll('.ui-segment b,.or-tabs b').forEach(b=>{if(b.textContent.trim()==='0')b.remove();});
  // 7) Uzun sayfalar: data-tab="Ad" taşıyan bölümler sekmelere ayrılır. Adres çubuğundaki #bölüm kendi sekmesini açar,
  // form kaydından sonra aynı sekmede kalınır. Betik çalışmazsa bölümlerin hepsi alt alta görünür.
  content.querySelectorAll('[data-tabs]').forEach((root,index)=>{
    const parts=Array.from(root.querySelectorAll('[data-tab]')).filter(x=>x.closest('[data-tabs]')===root);
    const names=[...new Set(parts.map(x=>x.dataset.tab))];if(names.length<2)return;
    const key='admin_tab_'+location.pathname+'_'+index;
    const nav=document.createElement('div');nav.className='ui-segment ui-tabs';nav.setAttribute('role','tablist');
    const show=(name,save)=>{
      parts.forEach(x=>x.classList.toggle('is-tab-hidden',x.dataset.tab!==name));
      nav.querySelectorAll('button').forEach(b=>{const on=b.dataset.name===name;b.classList.toggle('active',on);b.setAttribute('aria-selected',String(on));});
      if(save)try{sessionStorage.setItem(key,name);}catch{}
    };
    names.forEach(name=>{
      const b=document.createElement('button');b.type='button';b.setAttribute('role','tab');b.dataset.name=name;b.textContent=name;
      const count=parts.filter(x=>x.dataset.tab===name).reduce((t,x)=>t+(+x.dataset.count||0),0);
      if(count){const n=document.createElement('b');n.textContent=count;b.appendChild(n);}
      b.addEventListener('click',()=>{show(name,true);if(location.hash)history.replaceState(null,'',location.pathname+location.search);});nav.appendChild(b);
    });
    parts[0].before(nav);
    const fromHash=()=>{let id='';try{id=decodeURIComponent(location.hash.slice(1));}catch{}const el=id&&document.getElementById(id);const part=el&&el.closest('[data-tab]');if(!part||!parts.includes(part))return false;show(part.dataset.tab,true);el.scrollIntoView({block:'start'});return true;};
    let saved=null;try{saved=sessionStorage.getItem(key);}catch{}
    // Doğrulama hatası olan alan hangi sekmedeyse o açılır.
    const bad=root.querySelector('.input-validation-error');const badPart=bad&&bad.closest('[data-tab]');
    if(badPart)show(badPart.dataset.tab,false);
    else if(!fromHash())show(names.includes(saved)?saved:names[0],false);
    addEventListener('hashchange',fromHash);
    // Zorunlu alan kapalı sekmedeyse kaydederken o sekme açılır (ilk hatalı alan geçerlidir).
    let busy=false;
    root.addEventListener('invalid',e=>{if(busy)return;busy=true;setTimeout(()=>{busy=false;},0);const part=e.target.closest('[data-tab]');if(part)show(part.dataset.tab,false);},true);
  });
  // Açık menü dışına tıklanınca kapanır.
  document.addEventListener('click',e=>{document.querySelectorAll('details.ui-menu[open]').forEach(m=>{if(!m.contains(e.target))m.open=false;});});
})();
// Arama kutusu: yazarken adı eşleşen sayfalar listelenir; Enter kayıtlarda arar. "/" tuşu kutuya götürür.
(function(){
  const input=document.getElementById('admin-q'),list=document.getElementById('admin-jump');if(!input||!list)return;
  const links=Array.from(list.querySelectorAll('a'));
  const plain=t=>t.toLocaleLowerCase('tr').normalize('NFD').replace(/[\u0300-\u036f]/g,'').replace(/ı/g,'i');
  const names=links.map(a=>plain(a.textContent));
  const refresh=()=>{const q=plain(input.value.trim());let n=0;links.forEach((a,i)=>{const on=q.length>1&&n<6&&names[i].includes(q);a.hidden=!on;if(on)n++;});list.hidden=n===0;};
  input.addEventListener('input',refresh);input.addEventListener('focus',refresh);
  input.form.addEventListener('focusout',e=>{if(!input.form.contains(e.relatedTarget))list.hidden=true;});
  input.form.addEventListener('keydown',e=>{
    if(e.key==='Escape'){list.hidden=true;input.blur();return;}
    if(e.key!=='ArrowDown'&&e.key!=='ArrowUp')return;
    const items=[input,...links.filter(a=>!a.hidden)];const i=items.indexOf(document.activeElement);
    e.preventDefault();items[(i+(e.key==='ArrowDown'?1:-1)+items.length)%items.length].focus();
  });
  // Kayıt araması olmayan rolde (muhasebe) Enter ilk sayfayı açar.
  input.form.addEventListener('submit',e=>{if(input.form.hasAttribute('action'))return;e.preventDefault();const first=links.find(a=>!a.hidden);if(first)first.click();});
  document.addEventListener('keydown',e=>{if(e.key==='/'&&!e.ctrlKey&&!e.metaKey&&!e.altKey&&!e.target.closest('input,textarea,select,[contenteditable]')){e.preventDefault();input.focus();}});
  document.addEventListener('keydown',e=>{if(e.key==='Escape')document.querySelectorAll('details.ui-menu[open]').forEach(m=>{m.open=false;});});
})();
// Dar ekranda seçili sekme kaydırılan şeritte görünür kalır.
(function(){const tab=document.querySelector('.admin-local__tabs a.active');if(tab){const bar=tab.parentElement;bar.scrollLeft=tab.offsetLeft-bar.offsetLeft-12;}})();
