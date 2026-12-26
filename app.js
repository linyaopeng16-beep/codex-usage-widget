'use strict';
const $=s=>document.querySelector(s);
const theme=$('#theme');
function themeIcon(){
 const dark=document.documentElement.dataset.mode==='dark';
 theme.querySelector('use').setAttribute('href',dark?'#sun':'#moon');
 theme.title=dark?'切换到浅色模式':'切换到深色模式';
 theme.setAttribute('aria-label', theme.title);
}
themeIcon();
theme.addEventListener('click',()=>{
 const mode=document.documentElement.dataset.mode==='dark'?'light':'dark';
 document.documentElement.dataset.mode=mode;
 try{localStorage.setItem('meter-theme',mode)}catch(e){}
 themeIcon();
});

// Draw the fine contour lines behind the actual Windows widget renders.
const svg=$('#wave');
for(let i=0;i<46;i++){
 const t=i/45;
 const path=document.createElementNS('http://www.w3.org/2000/svg','path');
 let d='';
 for(let x=0;x<=880;x+=4){
  const y=302+85*t+80*Math.sin(x/119-1.6*t)+
    79*Math.cos(x/79-2+2.7*t)-57*Math.sin(x/173+2.6*t)+18*Math.sin(x/46+t);
  d+=(x===0?'M':'L')+x+' '+y.toFixed(1);
 }
 path.setAttribute('d',d);
 path.setAttribute('opacity',(.13+.24*Math.sin(t*Math.PI)).toFixed(2));
 svg.append(path);
}
const art=$('#art'), image=$('#preview'), targets=$('#targets'), caption=$('#caption');
let period='all', panel='session';
for (const key of ['all','models','7','30','models7','models30','sessions','sessions7','sessions30','badge']){
 const img=new Image();img.src='img/'+key+'.png?v=1.4.0';
}
function show(next,filter){
 if(filter)period=filter;
 panel=next;
 const offer=next==='offer', session=next==='session'||offer, closed=next==='badge', list=next==='sessions';
 const report=next==='models'||list;
 const file=(session||closed)?next:report?next+(period==='all'?'':period):period;
 const name=session?'会话明细':closed?'已收起，点击百分比重新打开':(period==='all'?'全部':'近 '+period+' 天')+(list?'会话列表':next==='models'?'模型统计':'热力图');
 const [w,h]=offer?[268,543]:session?[268,507]:closed?[65,26]:[480,343];
 image.width=w*2;image.height=h*2;
 image.src='img/'+file+'.png?v=1.4.0';
 image.alt='Codex Meter 示例 · '+name;
 art.className='art'+(closed?' collapsed':session?'':' layout');
 targets.replaceChildren();
 function action(label,x,y,width,height,fn){
  const button=document.createElement('button');
  Object.assign(button.style,{left:x/w*100+'%',top:y/h*100+'%',width:width/w*100+'%',height:height/h*100+'%'});
  button.title=label;button.setAttribute('aria-label',label);button.onclick=fn;targets.append(button);
 }
 if(session){
  const foot=offer?471:435;
  action('打开用量与热力图',6,foot,100,36,()=>show('all'));
  if(offer){
   action('模拟一键升级',140,440,117,30,()=>{show('session');caption.textContent='演示结束 · 未下载或安装任何文件';});
  }else{
   action('模拟检查更新',107,foot,79,36,()=>show('offer'));
  }
  action('关闭示例面板',187,foot,77,36,()=>show('badge'));
 }else if(!closed){
  action('返回明细',7,7,86,26,()=>show('session'));
  action('概览',99,7,44,26,()=>show('all'));
  action('模型',146,7,44,26,()=>show('models'));
  action('会话',193,7,44,26,()=>show('sessions'));
  action('重新显示示例',240,7,26,26,()=>{show(panel);if(!list)caption.textContent='演示使用虚构数据';});
  action('全部',325,5,39,30,()=>show(panel,'all'));
  action('近 30 天',364,5,42,30,()=>show(panel,'30'));
  action('近 7 天',406,5,39,30,()=>show(panel,'7'));
  if(list){
   for(let row=0;row<6;row++){
    action('模拟打开第 '+(row+1)+' 条会话',12,65+row*34,456,34,()=>{
     show('badge');caption.textContent='已模拟收起挂件 · 安装后会在 Codex 中打开对应对话';
    });
   }
  }
  action('关闭示例面板',445,6,29,28,()=>show('badge'));
 }
 action(closed?'打开明细':'收起演示挂件',w-65,h-26,65,26,()=>show(closed?'session':'badge'));
 caption.textContent=list?'示例数据 · 点击任一会话，模拟跳转':offer?'升级演示 · 版本号为示例，点击不会安装':'示例数据 · '+(closed?'点击百分比重新打开':session?'点击切换预览':'可在面板内切换统计周期');
 document.querySelectorAll('[data-panel]').forEach(b=>b.setAttribute('aria-pressed',String(b.dataset.panel===(offer?'session':next))));
}
document.querySelectorAll('[data-panel]').forEach(b=>b.addEventListener('click',()=>show(b.dataset.panel)));
show('session');