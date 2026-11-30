import { lazy, Suspense, useState, type ReactNode } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter, Link, NavLink, Navigate, Route, Routes, useLocation } from 'react-router-dom';
import { Bell, Menu, Moon, ScanLine, Sun, UserRound, Wrench } from 'lucide-react';
import { Busy, Empty, Provider, useData, useSession, type Note } from './core';
import { AnalysisPage, History, StartAnalysis } from './analysis';
import { Auth, Community, Costs, Dashboard, Devices, GuideDetail, Guides, Home, Maintenance, Notices, Profile } from './pages';
import './style.css';

const Admin=lazy(()=>import('./management').then(m=>({default:m.Admin})));
const Performance=lazy(()=>import('./management').then(m=>({default:m.Performance})));
const navigation=[['/guides','Rehberler'],['/photo','Fotoğraf'],['/costs','Maliyet'],['/community','Topluluk']];
const workspace=[['/dashboard','Panelim'],['/history','Arıza geçmişim'],['/devices','Cihazlarım'],['/maintenance','Bakım takvimi'],['/performance','Performans']];
function Guard({children,admin=false}:{children:ReactNode;admin?:boolean}){
 const s=useSession();const loc=useLocation();
 if(s.busy)return <Busy/>;
 if(!s.user)return <Navigate to={'/login?next='+encodeURIComponent(loc.pathname+loc.search)} replace/>;
 return admin&&s.user.role!=='Admin'?<Empty>Bu sayfa yönetici yetkisi gerektirir.</Empty>:children;
}
function Layout(){
 const s=useSession();const notes=useData<Note[]>(s.user?'/notifications':null,s.version,15000);const unread=notes.data?.filter(n=>!n.seen).length??0;
 const [open,setOpen]=useState(false);const [dark,setDark]=useState(()=>localStorage.getItem('fix-theme')==='dark');
 function theme(){localStorage.setItem('fix-theme',dark?'light':'dark');setDark(!dark);}
 const protect=(page:ReactNode)=><Guard>{page}</Guard>;
 return <div className={'app '+(dark?'dark':'')}><header className="top"><div className="shell row between">
  <Link className="logo" to="/"><span><Wrench size={21}/></span>FixIt<strong>Now</strong></Link>
  <nav aria-label="Ana menü" className="row top-nav">{navigation.map(([to,title])=><NavLink key={to} to={to}>{title}</NavLink>)}</nav>
  <div className="row tools"><button className="icon" aria-label={dark?'Açık tema':'Koyu tema'} onClick={theme}>{dark?<Sun size={20}/>:<Moon size={20}/>}</button>
  {s.user?<><Link className="icon bell" aria-label={'Bildirimler, '+unread+' okunmadı'} to="/notifications"><Bell size={20}/>{unread>0&&<b>{unread}</b>}</Link><Link to="/profile" className="icon" aria-label="Profil"><UserRound size={20}/></Link></>:<Link className="button desktop" to="/login">Giriş yap</Link>}
  <Link className="primary desktop" to="/new"><ScanLine size={17}/> Yeni analiz</Link><button className="icon mobile" aria-expanded={open} aria-label="Menü" onClick={()=>setOpen(x=>!x)}><Menu size={21}/></button></div>
 </div></header>
 {open&&<nav className="shell mobile-nav" onClick={()=>setOpen(false)}>{navigation.map(([to,t])=><Link key={to} to={to}>{t}</Link>)}<Link to="/new">Yeni analiz</Link>{!s.user&&<Link to="/login">Giriş yap</Link>}</nav>}
 {s.user&&<nav aria-label="Hesap menüsü" className="shell workspace row">{workspace.map(([to,t])=><NavLink key={to} to={to}>{t}</NavLink>)}{s.user.role==='Admin'&&<NavLink to="/admin">Yönetim</NavLink>}<button onClick={s.logout}>Çıkış yap</button></nav>}
 <main className="shell content"><Suspense fallback={<Busy/>}><Routes>
 <Route path="/" element={<Home/>}/><Route path="/login" element={<Auth key="login"/>}/><Route path="/register" element={<Auth key="register" register/>}/>
 <Route path="/new" element={<StartAnalysis key="new"/>}/><Route path="/photo" element={<StartAnalysis key="photo" photo/>}/><Route path="/analysis/:id" element={<AnalysisPage/>}/>
 <Route path="/guides" element={<Guides/>}/><Route path="/guides/:id" element={<GuideDetail/>}/><Route path="/costs" element={<Costs/>}/><Route path="/community" element={<Community/>}/>
 <Route path="/dashboard" element={protect(<Dashboard/>)}/><Route path="/history" element={protect(<History/>)}/><Route path="/devices" element={protect(<Devices/>)}/><Route path="/maintenance" element={protect(<Maintenance/>)}/>
 <Route path="/notifications" element={protect(<Notices/>)}/><Route path="/profile" element={protect(<Profile/>)}/><Route path="/performance" element={protect(<Performance/>)}/>
 <Route path="/admin" element={<Guard admin><Admin/></Guard>}/><Route path="*" element={<Empty>Sayfa bulunamadı. <Link to="/">Ana sayfa</Link></Empty>}/>
 </Routes></Suspense></main>
 <footer className="shell row between"><Link className="row" to="/"><Wrench size={17}/> FixItNow</Link><Link to="/guides">Tamir rehberleri</Link></footer></div>;
}
createRoot(document.getElementById('root')!).render(<BrowserRouter><Provider><Layout/></Provider></BrowserRouter>);
