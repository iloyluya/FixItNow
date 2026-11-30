import { useState, type FormEvent } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { Activity, ArrowDownRight, ArrowRight, BookOpen, CalendarDays, Car, CircuitBoard, Coffee, Gauge, Laptop, ListChecks, Package, ScanLine, ShieldCheck, Smartphone, Star, WashingMachine, Wifi, Wrench } from 'lucide-react';
import { motion } from 'framer-motion';
import { api, Busy, Empty, Heading, LoginLink, Risk, states, trDate, useData, useSession, values, type Category, type Device, type Note, type SessionLogin } from './core';

const icons=[Laptop,Smartphone,Car,Gauge,WashingMachine,Coffee,Wifi,Package];
export function Home(){
 const nav=useNavigate();const categories=useData<Category[]>('/categories');const stats=useData<{scenarios:number;guides:number;categories:number}>('/catalog-stats');
 function start(e:FormEvent<HTMLFormElement>){const data=values(e);nav('/new',{state:{text:String(data.text)}});}
 return <><section className="hero"><motion.div initial={{opacity:0,y:9}} animate={{opacity:1,y:0}} className="hero-copy">
 <div className="hero-label"><Activity size={16}/> Akıllı arıza asistanı</div><h1>Sorunu Anlat, Çözümü Birlikte Bulalım.</h1>
 <p>Bilgisayarınız, telefonunuz, aracınız veya ev aletiniz mi arızalandı? FixItNow ile olası sorunu keşfedin ve güvenli çözüm adımlarını öğrenin.</p>
 <form className="hero-search" onSubmit={start}><input name="text" aria-label="Yaşadığınız arızayı anlatın" placeholder="Yaşadığınız arızayı anlatın..." required minLength={8} maxLength={2000}/><button className="primary"><ScanLine size={18}/> Analiz et</button></form>
 </motion.div><div className="hero-visual" aria-hidden="true"><div className="scan-ring"/><div className="scan-ring secondary"/><div className="scan-box"><Wrench size={67} strokeWidth={1.45}/></div><div className="scan-chip chip-one"><CircuitBoard size={23}/></div><div className="scan-chip chip-two"><Activity size={26}/></div><div className="scan-chip chip-three"><ShieldCheck size={22}/></div><div className="crosshair top-cross">+</div><div className="crosshair bottom-cross">+</div></div></section>
 <div className="statstrip"><div><strong>{stats.data?.scenarios??'—'}</strong><small>Arıza senaryosu</small></div><div><strong>{stats.data?.guides??'—'}</strong><small>Tamir rehberi</small></div><div><strong>{stats.data?.categories??'—'}</strong><small>Cihaz kategorisi</small></div></div>
 <section className="section"><div className="row between"><h2>Cihaz türünü seçin</h2><Link to="/guides" className="row">Tüm rehberler <ArrowRight size={16}/></Link></div>
 {!categories.data?<Busy error={categories.error}/>:<div className="tiles">{categories.data.map(c=>{const Icon=icons[c.id-1]??Package;return <Link to={'/new?category='+c.id} className="card tile" key={c.id}><span className="icon-tile"><Icon size={23}/></span><strong>{c.name}</strong><ArrowDownRight className="tile-arrow" size={17}/></Link>;})}</div>}</section></>;
}
export function Auth({register=false}:{register?:boolean}){
 const session=useSession();const nav=useNavigate();const [query]=useSearchParams();const [busy,setBusy]=useState(false);
 async function send(e:FormEvent<HTMLFormElement>){
  const data=values(e);setBusy(true);
  try{const r=await api.post<SessionLogin>(register?'/register':'/login',data);session.login(r.data);
    const next=query.get('next');nav(next?.startsWith('/')&&!next.startsWith('//')&&!next.includes('\\')?next:'/dashboard');}
  catch(err){session.error(err);}finally{setBusy(false);}
 }
 return <form className="card narrow stack" onSubmit={send}><span className="icon-tile"><Wrench size={23}/></span><h1>{register?'Kayıt ol':'Giriş yap'}</h1>
 {register&&<label>Ad soyad<input name="name" required minLength={2} maxLength={80}/></label>}
 <label>E-posta<input name="email" type="email" autoComplete="email" required/></label>
 <label>Şifre<input name="password" type="password" minLength={register?10:undefined} autoComplete={register?'new-password':'current-password'} required/></label>
 <button className="primary" disabled={busy}>{register?'Hesap oluştur':'Giriş yap'}</button>
 <Link to={(register?'/login':'/register')+(query.size?'?'+query:'')}>{register?'Hesabın var mı? Giriş yap':'Hesabın yok mu? Kayıt ol'}</Link></form>;
}
export function Dashboard(){
 const session=useSession();const saved=useData<{id:number;title:string}[]>('/saved',session.version);
 const cards=[{to:'/new',name:'Yeni arıza analizi',Icon:ScanLine},{to:'/history',name:'Arıza geçmişim',Icon:ListChecks},{to:'/devices',name:'Cihazlarım',Icon:Laptop},{to:'/maintenance',name:'Bakım takvimi',Icon:CalendarDays}];
 return <><Heading title={'Merhaba, '+session.user?.name}/><div className="tiles">{cards.map(({to,name,Icon})=><Link className="card tile" to={to} key={to}><span className="icon-tile"><Icon/></span><strong>{name}</strong></Link>)}</div>
 <section className="card stack section"><h2>Kaydedilen rehberler</h2>{!saved.data?<Busy error={saved.error}/>:!saved.data.length?<Empty>Henüz kaydedilen rehber yok. <Link to="/guides">Rehberlere göz at</Link></Empty>:saved.data.map(x=><Link key={x.id} to={'/guides/'+x.id} className="row"><BookOpen size={17}/>{x.title}</Link>)}</section></>;
}
type Guide={id:number;title:string;explanation:string;risk:string;minutes:number;deviceCategoryId:number};
export function Guides(){
 const [query,setQuery]=useSearchParams();const data=useData<Guide[]>('/guides?'+query);const cats=useData<Category[]>('/categories');
 function search(e:FormEvent<HTMLFormElement>){const v=values(e);const q=new URLSearchParams();for(const [k,val] of Object.entries(v))if(val)q.set(k,String(val));setQuery(q);}
 return <><Heading title="Tamir rehberleri"/><form className="card row wrap" onSubmit={search}><input aria-label="Rehber ara" name="search" defaultValue={query.get('search')??''} placeholder="Rehber ara"/><select aria-label="Cihaz türü" name="category" defaultValue={query.get('category')??''}><option value="">Tüm cihaz türleri</option>{cats.data?.map(c=><option key={c.id} value={c.id}>{c.name}</option>)}</select><button className="primary">Filtrele</button></form>
 {!data.data?<Busy error={data.error}/>:!data.data.length?<Empty>Rehber bulunamadı.</Empty>:<div className="cards section">{data.data.map(x=><Link className="card stack guide-card" key={x.id} to={'/guides/'+x.id}><div className="row between"><span className="icon-tile"><BookOpen size={21}/></span><Risk risk={x.risk}/></div><h3>{x.title}</h3><small>{x.minutes?x.minutes+' dk':'Servis'} · {cats.data?.find(c=>c.id===x.deviceCategoryId)?.name}</small></Link>)}</div>}</>;
}
export function GuideDetail(){
 const {id}=useParams();const s=useSession();const data=useData<Guide&{tools:string;steps:string[];symptoms:string[];avg:number;count:number;stars:number;saved:boolean}>('/guides/'+id,s.version);
 const g=data.data;
 async function review(stars:number,saved:boolean){try{await api.put('/guides/'+id+'/review',{stars,saved});s.refresh();s.toast(saved?'Rehber kaydınız güncellendi.':'Değerlendirme güncellendi.');}catch(e){s.error(e);}}
 if(!g)return <Busy error={data.error}/>;
 return <><Heading title={g.title}><Risk risk={g.risk}/></Heading><div className="analysis-grid"><section className="card stack"><div className="guide-art"><BookOpen size={45}/><Wrench size={31}/></div><h2>Muhtemel neden</h2><p>{g.explanation}</p><h2>Belirtiler</h2><div className="row wrap">{g.symptoms.map(x=><span key={x} className="pill">{x}</span>)}</div><h2>{g.risk==='high'?'Güvenli yönlendirme':'Kontrol adımları'}</h2><ol className="steps">{g.steps.map((x,i)=><li key={i}>{x}</li>)}</ol></section>
 <aside className="card stack"><h2>Rehber özeti</h2><small>{g.minutes?g.minutes+' dakika · ':''}{g.risk==='high'?'Profesyonel servis':g.tools}</small><div className="row"><Star size={18}/> {g.avg.toLocaleString('tr-TR',{maximumFractionDigits:1})} / 5 · {g.count} oy</div>
 {s.user?<><button className="button" onClick={()=>review(g.stars,!g.saved)}>{g.saved?'Kaydı kaldır':'Rehberi kaydet'}</button><label>Değerlendir<select value={g.stars} onChange={e=>review(Number(e.target.value),g.saved)}>{[0,1,2,3,4,5].map(x=><option key={x} value={x}>{x===0?'Puan ver':x+' yıldız'}</option>)}</select></label></>:<LoginLink path={'/guides/'+id}/>}</aside></div></>;
}
export function Devices(){
 const s=useSession();const [edit,setEdit]=useState<Device>();const rows=useData<Device[]>('/devices',s.version);const cats=useData<Category[]>('/categories');
 async function submit(e:FormEvent<HTMLFormElement>){const form=e.currentTarget;const v=values(e);const payload={...v,deviceCategoryId:Number(v.deviceCategoryId),purchased:v.purchased||null,warranty:v.warranty||null};
  try{if(edit)await api.put('/devices/'+edit.id,payload);else await api.post('/devices',payload);form.reset();setEdit(undefined);s.refresh();s.toast('Cihaz kaydedildi.');}catch(err){s.error(err);}}
 async function remove(id:number){if(!confirm('Cihaz ve bakım kayıtları kaldırılsın mı?'))return;try{await api.delete('/devices/'+id);s.refresh();}catch(e){s.error(e);}}
 return <><Heading title="Cihazlarım"/><div className="analysis-grid"><div className="stack">{!rows.data?<Busy error={rows.error}/>:!rows.data.length?<Empty>Henüz cihaz eklemediniz.</Empty>:rows.data.map(x=><article className="card stack" key={x.id}><div className="row between"><h2>{x.name}</h2><small>{cats.data?.find(c=>c.id===x.deviceCategoryId)?.name}</small></div><div className="row wrap"><small>{x.brand} {x.model}</small>{x.warranty&&<small>Garanti {trDate(x.warranty)}</small>}</div><div className="row wrap"><Link className="button" to={'/new?device='+x.id}>Analiz</Link><Link className="button" to={'/history?device='+x.id}>Geçmiş</Link><Link className="button" to={'/maintenance?device='+x.id}>Bakım</Link><button className="button" onClick={()=>setEdit(x)}>Düzenle</button><button className="button danger" onClick={()=>remove(x.id)}>Sil</button></div></article>)}</div>
 <form key={edit?.id??0} className="card stack" onSubmit={submit}><h2>{edit?'Cihazı düzenle':'Cihaz ekle'}</h2><label>Cihaz adı<input name="name" required minLength={2} maxLength={100} defaultValue={edit?.name}/></label>
 <label>Kategori<select name="deviceCategoryId" defaultValue={edit?.deviceCategoryId??''} required><option value="">Seçin</option>{cats.data?.map(c=><option key={c.id} value={c.id}>{c.name}</option>)}</select></label>
 <div className="form-grid"><label>Marka<input name="brand" defaultValue={edit?.brand} maxLength={80}/></label><label>Model<input name="model" defaultValue={edit?.model} maxLength={80}/></label></div>
 <label>Satın alma tarihi<input name="purchased" type="date" defaultValue={edit?.purchased||''}/></label><label>Garanti bitişi<input name="warranty" type="date" defaultValue={edit?.warranty||''}/></label><div className="row"><button className="primary">Kaydet</button>{edit&&<button type="button" className="button" onClick={()=>setEdit(undefined)}>İptal</button>}</div></form></div></>;
}
type Care={id:number;deviceId:number;device:string;name:string;due:string;intervalDays:number;completed?:string};
export function Maintenance(){
 const s=useSession();const [query]=useSearchParams();const filter=query.get('device');
 const rows=useData<Care[]>('/maintenance',s.version);const devices=useData<Device[]>('/devices');
 const list=rows.data?.filter(x=>!filter||String(x.deviceId)===filter);
 async function submit(e:FormEvent<HTMLFormElement>){const form=e.currentTarget;const v=values(e);try{await api.post('/maintenance',{...v,deviceId:Number(v.deviceId),intervalDays:Number(v.intervalDays)});form.reset();s.refresh();s.toast('Bakım planlandı.');}catch(err){s.error(err);}}
 async function act(id:number,done:boolean){try{if(done)await api.post('/maintenance/'+id+'/done');else await api.delete('/maintenance/'+id);s.refresh();}catch(e){s.error(e);}}
 return <><Heading title="Bakım takvimi">{filter&&<Link className="button" to="/maintenance">Tüm cihazlar</Link>}</Heading><div className="analysis-grid"><div className="stack">{!rows.data?<Busy error={rows.error}/>:!list?.length?<Empty>Planlanmış bakım kaydı yok.</Empty>:list.map(x=><article className="card row between wrap" key={x.id}><div><h3>{x.name}</h3><small>{x.device} · {trDate(x.due)}{x.intervalDays>0?' · '+x.intervalDays+' günde bir':''}</small></div><div className="row wrap">{x.completed?<span className="pill low">Tamamlandı · {trDate(x.completed)}</span>:<button className="button" onClick={()=>act(x.id,true)}>Tamamla</button>}<button className="button danger" onClick={()=>act(x.id,false)}>Sil</button></div></article>)}</div>
 <form className="card stack" onSubmit={submit} key={filter??''}><h2>Bakım planla</h2><label>Cihaz<select key={devices.data?.length??'loading'} name="deviceId" defaultValue={filter??''} required><option value="">Cihaz seçin</option>{devices.data?.map(x=><option key={x.id} value={x.id}>{x.name}</option>)}</select></label><label>Bakım adı<input name="name" required minLength={2} maxLength={100}/></label><label>Tarih<input name="due" type="date" required min={new Date().toLocaleDateString('sv-SE')}/></label><label>Tekrar aralığı (gün)<input type="number" name="intervalDays" defaultValue={0} min={0} max={730}/><small>Tek seferlik bakım için 0</small></label><button className="primary" disabled={!devices.data?.length}>Planla</button>{devices.data?.length===0&&<Link to="/devices">Önce cihaz ekle</Link>}</form></div></>;
}
export function Notices(){
 const s=useSession();const rows=useData<Note[]>('/notifications',s.version,12000);
 const read=()=>api.post('/notifications/read').then(s.refresh).catch(s.error);
 return <><Heading title="Bildirimler"><button className="button" disabled={!rows.data?.some(n=>!n.seen)} onClick={read}>Tümünü okundu işaretle</button></Heading>{!rows.data?<Busy error={rows.error}/>:!rows.data.length?<Empty>Bildirim yok.</Empty>:<div className="stack">{rows.data.map(n=><Link className={'card row between '+(n.seen?'':'unread')} key={n.id} to={n.link}><span>{n.text}</span><small>{trDate(n.created)}</small></Link>)}</div>}</>;
}
export function Profile(){
 const s=useSession();const nav=useNavigate();
 async function save(e:FormEvent<HTMLFormElement>){try{const r=await api.put('/me',values(e));s.update(r.data);s.toast('Profil güncellendi.');}catch(err){s.error(err);}}
 async function password(e:FormEvent<HTMLFormElement>){const form=e.currentTarget;try{const r=await api.put<SessionLogin>('/me/password',values(e));s.login(r.data);form.reset();s.toast('Şifre güncellendi.');}catch(err){s.error(err);}}
 async function remove(e:FormEvent<HTMLFormElement>){const v=values(e);if(!confirm('Hesap ve kişisel analiz kayıtları silinsin mi?'))return;try{await api.delete('/me',{data:v});s.logout();nav('/');}catch(err){s.error(err);}}
 return <><Heading title="Profil"/><div className="cards"><form className="card stack" onSubmit={save}><h2>Hesap bilgileri</h2><label>Ad soyad<input name="name" defaultValue={s.user?.name} required minLength={2} maxLength={80}/></label><label>E-posta<input readOnly value={s.user?.email??''}/></label><button className="primary">Kaydet</button></form>
 <form className="card stack" onSubmit={password}><h2>Şifre değiştir</h2><label>Mevcut şifre<input name="password" type="password" autoComplete="current-password" required/></label><label>Yeni şifre<input name="newPassword" type="password" minLength={10} autoComplete="new-password" required/></label><button className="primary">Şifreyi değiştir</button></form>
 <form className="card stack" onSubmit={remove}><h2>Hesabı sil</h2><label>Mevcut şifre<input name="password" type="password" required/></label><button className="button danger">Hesabı sil</button></form></div></>;
}
const currency=new Intl.NumberFormat('tr-TR',{style:'currency',currency:'TRY'});
export function Costs(){
 const [rows,setRows]=useState<{id:number;name:string;parts:number;labor:number}[]>([]);
 function add(e:FormEvent<HTMLFormElement>){const form=e.currentTarget;const v=values(e);setRows(old=>[...old,{id:Date.now(),name:String(v.name),parts:Number(v.parts),labor:Number(v.labor)}]);form.reset();}
 const best=Math.min(...rows.map(r=>r.parts+r.labor));
 return <><Heading title="Tamir maliyeti"/><div className="analysis-grid"><div className="stack">{!rows.length?<Empty>Karşılaştırmak için bir senaryo ekleyin.</Empty>:rows.map(r=><article className="card stack" key={r.id}><div className="row between"><h2>{r.name}</h2>{rows.length>1&&r.parts+r.labor===best&&<span className="pill low">En düşük toplam</span>}</div><small>Parça {currency.format(r.parts)} · İşçilik {currency.format(r.labor)}</small><div className="row between"><strong className="fit">{currency.format(r.parts+r.labor)}</strong><button className="button danger" onClick={()=>setRows(old=>old.filter(x=>x.id!==r.id))}>Kaldır</button></div></article>)}</div>
 <form className="card stack" onSubmit={add}><h2>Senaryo ekle</h2><label>Tamir türü<input name="name" maxLength={100} placeholder="Örn. Batarya değişimi" required/></label><label>Parça (₺)<input name="parts" type="number" step=".01" min={0} max={10000000} required/></label><label>İşçilik (₺)<input name="labor" type="number" step=".01" min={0} max={10000000} required/></label><small>Toplam, girdiğiniz fiyatlardan hesaplanır.</small><button className="primary">Karşılaştırmaya ekle</button></form></div></>;
}
type Post={id:number;title:string;text:string;solved:boolean;state:string;author:string;mine:boolean;created:string};
type Comment={id:number;text:string;state:string;author:string;likes:number;liked:boolean};
export function Community(){
 const s=useSession();const rows=useData<Post[]>('/community',s.version);const [open,setOpen]=useState<number>();const comments=useData<Comment[]>(open?'/community/'+open+'/comments':null,s.version);
 async function create(e:FormEvent<HTMLFormElement>){const form=e.currentTarget;try{await api.post('/community',values(e));form.reset();s.refresh();s.toast('Gönderi moderasyon kuyruğuna alındı.');}catch(err){s.error(err);}}
 async function comment(e:FormEvent<HTMLFormElement>){const form=e.currentTarget;try{await api.post('/community/'+open+'/comments',values(e));form.reset();s.refresh();s.toast('Yorum moderasyon kuyruğuna alındı.');}catch(err){s.error(err);}}
 async function report(id:number,commentId?:number){const text=prompt('Şikâyet nedenini yazın.');if(!text?.trim())return;try{await api.post('/community/'+id+'/report',{text,commentId});s.toast('Şikâyet gönderildi.');}catch(e){s.error(e);}}
 async function like(c:Comment){try{if(c.liked)await api.delete('/comments/'+c.id+'/like');else await api.put('/comments/'+c.id+'/like');s.refresh();}catch(e){s.error(e);}}
 async function solve(id:number){try{await api.put('/community/'+id+'/solved');s.refresh();}catch(e){s.error(e);}}
 return <><Heading title="Topluluk"/><div className="analysis-grid"><div className="stack">{!rows.data?<Busy error={rows.error}/>:!rows.data.length?<Empty>Henüz yayınlanmış gönderi yok.</Empty>:rows.data.map(p=><article className="card stack" key={p.id}><div className="row between"><h2>{p.title}</h2><span className={'pill '+(p.solved?'low':'')}>{p.solved?'Çözüldü':states[p.state]}</span></div><small>{p.author} · {trDate(p.created)}</small><p>{p.text}</p><div className="row wrap"><button className="button" onClick={()=>setOpen(open===p.id?undefined:p.id)}>{open===p.id?'Yorumları kapat':'Yorumlar'}</button>{p.mine&&!p.solved&&<button className="button" onClick={()=>solve(p.id)}>Çözüldü işaretle</button>}{s.user&&p.state==='approved'&&<button className="button danger" onClick={()=>report(p.id)}>Şikâyet et</button>}</div>
 {open===p.id&&<div className="stack">{!comments.data?<Busy error={comments.error}/>:!comments.data.length?<small>Henüz yorum yok.</small>:comments.data.map(c=><div className="question stack tight" key={c.id}><small>{c.author} · {states[c.state]}</small><p>{c.text}</p>{s.user&&c.state==='approved'&&<div className="row"><button className="button" onClick={()=>like(c)}>{c.liked?'Beğeniyi kaldır':'Faydalı'} · {c.likes}</button><button className="button danger" onClick={()=>report(p.id,c.id)}>Şikâyet</button></div>}</div>)}
 {s.user&&p.state==='approved'&&<form className="stack" onSubmit={comment}><label>Yorum<textarea name="text" minLength={3} maxLength={2000} required/></label><button className="primary">Yorum gönder</button></form>}</div>}</article>)}</div>
 {s.user?<form className="card stack" onSubmit={create}><h2>Bir sorun paylaş</h2><label>Başlık<input name="title" minLength={3} maxLength={120} required/></label><label>Açıklama<textarea name="text" minLength={8} maxLength={2000} required/></label><button className="primary">Gönder</button></form>:<div className="card stack"><h2>Topluluğa katıl</h2><LoginLink path="/community"/></div>}</div></>;
}
