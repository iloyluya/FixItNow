import { useEffect, useState, type FormEvent } from 'react';
import { Link, useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { Activity, ArrowLeft, ArrowRight, Camera, Check, ChevronRight, Cpu, Download, ScanLine, ShieldCheck, Wrench } from 'lucide-react';
import { motion } from 'framer-motion';
import { api, Busy, Empty, Heading, Risk, download, outcomes, states, trDate, useData, useSession, type Category, type Device } from './core';

type Analysis={id:string;created:string;text:string;brand:string;model:string;deviceCategoryId?:number;deviceId?:number;state:string;outcome:string;mode:string;stage:number;revision:number;summary:string;hazard:boolean;next?:{id:number;question:string};answers:{id:number;question:string;yes:boolean}[];results:{title:string;explanation:string;risk:string;fit:number;guideId?:number;steps:string[]}[];images:{id:number;annotation:string;bytes:number}[]};
const stages=['Belirtiler değerlendiriliyor','İlgili senaryolar aranıyor','Karar ağacı hesaplanıyor','Olası nedenler sıralanıyor','Güvenlik kuralları denetleniyor','Sonuç hazırlanıyor'];

export function StartAnalysis({photo=false}:{photo?:boolean}){
 const [query]=useSearchParams();const location=useLocation();const session=useSession();const nav=useNavigate();const [busy,setBusy]=useState(false);
 const cats=useData<Category[]>('/categories');const devices=useData<Device[]>(session.user?'/devices':null);
 async function submit(e:FormEvent<HTMLFormElement>){
  e.preventDefault();const data=new FormData(e.currentTarget);const file=data.get('photo');
  if(file instanceof File){if(!file.size)data.delete('photo');else if(file.size>5242880||!['image/jpeg','image/png'].includes(file.type)){session.toast('En fazla 5 MB PNG veya JPEG kullanın.');return;}}
  setBusy(true);
  try{const r=await api.post<{id:string;key?:string}>('/analysis',data);if(r.data.key)sessionStorage.setItem('fix-guest-'+r.data.id,r.data.key);nav('/analysis/'+r.data.id);}
  catch(e){session.error(e);}finally{setBusy(false);}
 }
 return <><Heading title={photo?'Fotoğrafla arıza kaydı':'Yeni arıza analizi'}/><div className="analysis-grid"><form className="card stack" onSubmit={submit}>
   <label>Yaşadığınız sorunu anlatın<textarea autoFocus name="text" defaultValue={location.state?.text??''} placeholder="Örn. Bilgisayarım açılıyor ama ekran gelmiyor." required minLength={8} maxLength={2000}/></label>
   <div className="form-grid"><label>Cihaz türü<select key={cats.data?.length??'loading'} name="categoryId" defaultValue={query.get('category')??''}><option value="">Otomatik belirle</option>{cats.data?.map(c=><option key={c.id} value={c.id}>{c.name}</option>)}</select></label>
   {session.user&&<label>Kayıtlı cihaz<select key={devices.data?.length??'loading'} name="deviceId" defaultValue={query.get('device')??''}><option value="">Cihaz seç</option>{devices.data?.map(x=><option key={x.id} value={x.id}>{x.name}</option>)}</select></label>}
   <label>Marka<input name="brand" maxLength={80}/></label><label>Model<input name="model" maxLength={80}/></label></div>
   <label className="drop"><Camera size={19}/> Cihaz fotoğrafı {photo?'':'(isteğe bağlı)'}<input name="photo" type="file" accept="image/png,image/jpeg" required={photo}/><small>PNG / JPEG · En fazla 5 MB</small></label>
   <label>Fotoğraf notu<input name="annotation" maxLength={400} placeholder="Örn. Hasar sağ alt köşede"/></label>
   <button className="primary" disabled={busy}><ScanLine size={18}/>{busy?'Gönderiliyor…':'Analizi başlat'}</button>
 </form><aside className="card stack aside"><div className="icon-tile"><ShieldCheck/></div><h2>Güvenli teşhis</h2><p>Sonuçlar belirtilerle uyumu gösterir. Fotoğraf, notuyla birlikte arıza kaydına eklenir.</p>{!session.user&&<p>Geçmişi saklamak için <Link to="/login">giriş yapın</Link>.</p>}<Link to="/guides">Tamir rehberlerine göz at <ArrowRight size={15}/></Link></aside></div></>;
}
function Photo({id,row}:{id:string;row:Analysis['images'][number]}){
 const [src,setSrc]=useState('');const [failed,setFailed]=useState(false);
 useEffect(()=>{const ctl=new AbortController();let object='';api.get<Blob>('/analysis/'+id+'/images/'+row.id,{responseType:'blob',signal:ctl.signal}).then(r=>{if(!ctl.signal.aborted){object=URL.createObjectURL(r.data);setSrc(object);}}).catch(()=>{if(!ctl.signal.aborted)setFailed(true);});return()=>{ctl.abort();if(object)URL.revokeObjectURL(object);};},[id,row.id]);
 return <div className="photo stack">{failed?<small>Fotoğraf açılamadı.</small>:src?<img src={src} alt={row.annotation||'Arızalı cihaz fotoğrafı'}/>:<Busy/>}{row.annotation&&<small>{row.annotation}</small>}</div>;
}
export function AnalysisPage(){
 const {id=''}=useParams();const session=useSession();const [rev,setRev]=useState(0);const [busy,setBusy]=useState(false);
 const result=useData<Analysis>('/analysis/'+id,rev+session.version,1200);
 const data=result.data;const event=session.progress?.id===id&&session.progress.revision===data?.revision?session.progress:undefined;
 useEffect(()=>{if(!session.hub)return;const hub=session.hub;void hub.invoke('Watch',id,sessionStorage.getItem('fix-guest-'+id)).catch(()=>{});return()=>{void hub.invoke('Unwatch',id).catch(()=>{});};},[id,session.hub]);
 async function act(kind:string,yes=false){
  if(!data)return;setBusy(true);
  try{await api.post('/analysis/'+id+'/'+kind,{yes,revision:data.revision,nodeId:data.next?.id??0});setRev(r=>r+1);}
  catch(e){session.error(e);setRev(r=>r+1);}finally{setBusy(false);}
 }
 async function change(outcome:string){try{await api.put('/analysis/'+id+'/outcome',{outcome});setRev(r=>r+1);}catch(e){session.error(e);}}
 if(!data)return <Busy error={result.error}/>;
 const running=data.state==='running'||data.state==='queued';
 const step=running?(event?.state==='running'?Math.max(data.stage,event.stage):data.stage):data.stage;
 return <><Heading title="Akıllı teşhis asistanı"><span className={'pill '+(data.state==='done'?'low':'')}>{states[data.state]}</span></Heading>
  <div className="analysis-grid"><div className="stack"><article className="card stack"><div className="row between"><h2>Analiz sonucu</h2>{data.mode==='ollama'&&<span className="pill blue"><Cpu size={15}/>Ollama destekli</span>}</div>
  <p className="description">{data.text}</p>
  {running?<div className="stack"><ol className="progress">{stages.map((name,i)=><li className={step>=i+1?'current':''} key={name}>{step>i+1?<Check size={17}/>:<Activity size={17}/>} {name}</li>)}</ol><button className="button danger" onClick={()=>act('cancel')} disabled={busy}>Analizi iptal et</button></div>:
   <>{data.mode==='fallback'&&<small>Ollama kullanılamadı. Analiz kural motoruyla tamamlandı.</small>}
   {data.state==='cancelled'&&<p>Analiz durduruldu.</p>}{data.state==='failed'&&<p>Analiz başarısız. Yeni bir analiz başlatabilirsiniz.</p>}
   {data.summary&&<p className={'notice '+(data.hazard?'danger':'')}>{data.summary}</p>}
   {data.next&&<div className="question stack"><h3>{data.next.question}</h3><div className="row wrap"><button className="primary" onClick={()=>act('answer',true)} disabled={busy}>Evet</button><button className="button" onClick={()=>act('answer')} disabled={busy}>Hayır</button><button className="button" onClick={()=>act('cancel')} disabled={busy}>Analizi durdur</button></div></div>}
   {data.state==='done'&&data.answers.length>0&&<button className="button self" onClick={()=>act('back')} disabled={busy}><ArrowLeft size={16}/> Önceki soruya dön</button>}
   </>}
  </article>
  {data.results.map(r=><article className="card stack" key={r.guideId??r.title}><div className="row between wrap"><h2>{r.title}</h2><Risk risk={r.risk}/></div><div className="row"><strong className="fit">{r.fit}/100</strong><small>Belirti uyumu</small></div><p>{r.explanation}</p>{r.steps.length>0&&<ol className="steps">{r.steps.map(s=><li key={s}>{s}</li>)}</ol>}{r.guideId&&<Link className="row" to={'/guides/'+r.guideId}>Tamir rehberini aç <ChevronRight size={16}/></Link>}</article>)}
  </div><aside className="stack"><div className="card stack"><h2>Analiz kaydı</h2><small>{trDate(data.created)} {data.brand} {data.model}</small>{session.user&&!sessionStorage.getItem('fix-guest-'+id)&&<><label>Durum<select value={data.outcome} onChange={e=>change(e.target.value)}>{Object.entries(outcomes).map(([k,v])=><option key={k} value={k}>{v}</option>)}</select></label><button className="button" onClick={()=>download('/analysis/'+id+'/pdf','fixitnow-analiz.pdf').catch(session.error)}><Download size={16}/> PDF indir</button></>}</div>
  {data.answers.length>0&&<div className="card stack"><h2>Cevaplar</h2>{data.answers.map(a=><div key={a.id}><p>{a.question}</p><small>{a.yes?'Evet':'Hayır'}</small></div>)}</div>}
  {data.images.length>0&&<div className="card stack"><h2>Ekli fotoğraf</h2>{data.images.map(row=><Photo id={id} row={row} key={row.id}/>)}</div>}
  <Link className="button" to="/new"><Wrench size={16}/> Yeni analiz</Link></aside></div></>;
}
export function History(){
 const [query]=useSearchParams();const device=query.get('device');
 const data=useData<Analysis[]>('/history'+(device?'?device='+encodeURIComponent(device):''));
 return <><Heading title="Arıza geçmişim"><Link className="primary" to="/new">Yeni analiz</Link></Heading>{!data.data?<Busy error={data.error}/>:!data.data.length?<Empty>Kaydedilen analiz yok.</Empty>:<motion.div initial={{opacity:0}} animate={{opacity:1}} className="stack">{data.data.map(x=><Link key={x.id} className="card row between" to={'/analysis/'+x.id}><div className="stack tight"><h3>{x.text}</h3><small>{trDate(x.created)} · {[x.brand,x.model].filter(Boolean).join(' ')||'Cihaz bilgisi yok'}</small></div><span className="pill">{outcomes[x.outcome]}</span><ArrowRight size={18}/></Link>)}</motion.div>}</>;
}
