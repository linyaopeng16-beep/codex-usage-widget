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
for (const key of ['all','models','7','30','models7','models30','badge']){
 const img=new Image();img.src='img/'+key+'.png?v=1.1.0';
}
function show(next,filter){
 if(filter)period=filter;
 panel=next;
 const session=next==='session', closed=next==='badge', models=next==='models';
 const file=(session||closed)?next:models?'models'+(period==='all'?'':period):period;
 const name=session?'会话明细':closed?'已收起，点击百分比重新打开':(period==='all'?'全部':'近 '+period+' 天')+(models?'模型统计':'热力图');
 const [w,h]=session?[268,507]:closed?[65,26]:[480,343];
 image.width=w*2;image.height=h*2;
 image.src='img/'+file+'.png?v=1.1.0';
 image.alt='Codex Meter 示例 · '+name;
 art.className='art'+(closed?' collapsed':session?'':' layout');
 targets.replaceChildren();
 function action(label,x,y,width,height,fn){
  const button=document.createElement('button');
  Object.assign(button.style,{left:x/w*100+'%',top:y/h*100+'%',width:width/w*100+'%',height:height/h*100+'%'});
  button.title=label;button.setAttribute('aria-label',label);button.onclick=fn;targets.append(button);
 }
 if(session){
  action('打开用量与热力图',5,435,152,37,()=>show('all'));
  action('关闭示例面板',182,435,81,37,()=>show('badge'));
 }else if(!closed){
  action('返回明细',7,7,86,26,()=>show('session'));
  action('概览',99,7,44,26,()=>show('all'));
  action('模型',146,7,44,26,()=>show('models'));
  action('重新显示示例',194,7,26,26,()=>{show(panel);caption.textContent='演示使用固定示例数据';});
  action('全部',325,5,39,30,()=>show(panel,'all'));
  action('近 30 天',364,5,42,30,()=>show(panel,'30'));
  action('近 7 天',406,5,39,30,()=>show(panel,'7'));
  action('关闭示例面板',445,6,29,28,()=>show('badge'));
 }
 action(closed?'打开明细':'收起演示挂件',w-65,h-26,65,26,()=>show(closed?'session':'badge'));
 caption.textContent='示例数据 · '+(closed?'点击百分比重新打开':session?'点击切换预览':'可在面板内切换统计周期');
 document.querySelectorAll('[data-panel]').forEach(b=>b.setAttribute('aria-pressed',String(b.dataset.panel===next)));
}
document.querySelectorAll('[data-panel]').forEach(b=>b.addEventListener('click',()=>show(b.dataset.panel)));
show('session');