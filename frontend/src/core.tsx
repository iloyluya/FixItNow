import axios from 'axios';
import { createContext, useContext, useEffect, useMemo, useState, type ReactNode, type FormEvent } from 'react';
import { HubConnectionBuilder, type HubConnection } from '@microsoft/signalr';
import { Link } from 'react-router-dom';
import { CircleAlert, SearchX } from 'lucide-react';

export const api=axios.create({baseURL:'/api'});
export type User={id:number;name:string;email:string;role:string};
export type Category={id:number;name:string};
export type Device={id:number;name:string;deviceCategoryId:number;brand:string;model:string;purchased?:string;warranty?:string};
export type Note={id:number;text:string;link:string;seen:boolean;created:string};
export type SessionLogin={token:string;user:User};
export type Status={id:string;stage:number;state:string;revision:number};
export const risks:Record<string,string>={low:'Düşük risk',medium:'Orta risk',high:'Yüksek risk'};
export const outcomes:Record<string,string>={active:'Analiz devam ediyor',testing:'Çözüm deneniyor',solved:'Çözüldü',service:'Servise yönlendirildi'};
export const states:Record<string,string>={queued:'Sırada',running:'Analiz ediliyor',done:'Sonuç hazır',failed:'Başarısız',cancelled:'İptal edildi',pending:'İnceleme bekliyor',approved:'Yayında',hidden:'Gizlendi'};
api.interceptors.request.use(c=>{const token=sessionStorage.getItem('fix-token');if(token)c.headers.Authorization='Bearer '+token;
 const id=c.url?.match(/^\/analysis\/([a-f0-9-]{36})(?:\/|$)/i)?.[1];
 const key=id&&sessionStorage.getItem('fix-guest-'+id);
 if(key)c.headers['X-Session-Key']=key;
 return c;
});
export function explain(e:unknown){
 if(axios.isAxiosError(e))return e.response?.data?.error??({401:'Oturum için giriş yapın.',403:'Bu işlem için yetkiniz yok.',404:'Kayıt bulunamadı.',429:'İstek sınırına ulaşıldı. Bir dakika bekleyin.'} as Record<number,string>)[e.response?.status??0]??'Sunucuya ulaşılamadı veya işlem tamamlanamadı.';
 return e instanceof Error?e.message:'İşlem tamamlanamadı.';
}
export function useData<T>(route:string|null,version=0,interval=0):{data?:T;error?:string}{
 const [row,setRow]=useState<{route:string;data?:T;error?:string}>();
 useEffect(()=>{if(!route)return;const ctl=new AbortController();
  const load=()=>api.get<T>(route,{signal:ctl.signal}).then(r=>{if(!ctl.signal.aborted)setRow({route,data:r.data});}).catch(e=>{if(!ctl.signal.aborted)setRow({route,error:explain(e)});});
  void load();const timer=interval?setInterval(load,interval):undefined;
  return()=>{ctl.abort();clearInterval(timer);};
 },[route,version,interval]);
 return row?.route===route?row:{};
}
type Session={user?:User;busy:boolean;version:number;hub?:HubConnection;progress?:Status;refresh:()=>void;toast:(s:string)=>void;error:(e:unknown)=>void;login:(s:SessionLogin)=>void;update:(u:User)=>void;logout:()=>void};
const Context=createContext<Session>(null!);
export const useSession=()=>useContext(Context);
export function Provider({children}:{children:ReactNode}){
 const [token,setToken]=useState(()=>sessionStorage.getItem('fix-token')??'');
 const [user,setUser]=useState<User>();const [busy,setBusy]=useState(!!token);
 const [hub,setHub]=useState<HubConnection>();const [progress,setProgress]=useState<Status>();
 const [version,setVersion]=useState(0);const [toast,setToast]=useState('');
 const refresh=()=>setVersion(x=>x+1);
 const logout=()=>{sessionStorage.removeItem('fix-token');setToken('');setUser(undefined);};
 useEffect(()=>{
  if(!token){setBusy(false);return;}
  let active=true;api.get<User>('/me').then(r=>{if(active)setUser(r.data);}).catch(e=>{if(active&&axios.isAxiosError(e)&&e.response?.status===401)logout();}).finally(()=>{if(active)setBusy(false);});
  return()=>{active=false;};
 },[token]);
 useEffect(()=>{
  let active=true;const conn=new HubConnectionBuilder().withUrl('/hub',{accessTokenFactory:()=>token}).withAutomaticReconnect().build();
  conn.on('stage',(evt:Status)=>{setProgress(evt);if(evt.state!=='running')refresh();});
  conn.on('notice',(evt:Note)=>{setToast(evt.text);refresh();});
  conn.onreconnecting(()=>{if(active)setHub(undefined);});
  conn.onreconnected(()=>{if(active){setHub(conn);refresh();}});
  conn.start().then(()=>{if(active)setHub(conn);}).catch(()=>{});
  return()=>{active=false;setHub(undefined);void conn.stop();};
 },[token]);
 useEffect(()=>{if(toast){const id=setTimeout(()=>setToast(''),4000);return()=>clearTimeout(id);}},[toast]);
 const value=useMemo(()=>({user,busy,hub,progress,version,refresh,toast:setToast,error:(e:unknown)=>setToast(explain(e)),logout,update:setUser,
   login:(session:SessionLogin)=>{sessionStorage.setItem('fix-token',session.token);setToken(session.token);setUser(session.user);}}),[user,busy,hub,progress,version]);
 return <Context.Provider value={value}>{children}{toast&&<div className="toast" role="status">{toast}<button onClick={()=>setToast('')} aria-label="Kapat">×</button></div>}</Context.Provider>;
}
export function Heading({title,children}:{title:string;children?:ReactNode}){return <div className="heading"><h1>{title}</h1>{children}</div>;}
export function Busy({error}:{error?:string}){return error?<div className="empty" role="alert"><CircleAlert size={20}/>{error}</div>:<div className="skeleton" aria-label="Yükleniyor"/>;}
export function Empty({children}:{children:ReactNode}){return <div className="empty"><SearchX size={24}/>{children}</div>;}
export function Risk({risk}:{risk:string}){return <span className={'pill '+risk}>{risks[risk]??risk}</span>;}
export function LoginLink({path}:{path:string}){return <Link className="button" to={'/login?next='+encodeURIComponent(path)}>Giriş yap</Link>;}
export function values(e:FormEvent<HTMLFormElement>){e.preventDefault();return Object.fromEntries(new FormData(e.currentTarget));}
export function trDate(v:string){return new Date(v.length===10?v+'T12:00:00':v).toLocaleDateString('tr-TR');}
export async function download(path:string,name:string){const {data}=await api.get<Blob>(path,{responseType:'blob'});const url=URL.createObjectURL(data);const a=document.createElement('a');a.href=url;a.download=name;a.click();setTimeout(()=>URL.revokeObjectURL(url),1000);}
