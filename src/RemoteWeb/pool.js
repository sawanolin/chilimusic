// The same scene runs inside the isolated desktop view and the paired phone.
function createTidalRoom(parent,bridge) {
'use strict';
parent.innerHTML=`<div id="tidal-room" aria-label="ChiliMusic 液态唱片池">
  <div class="pool">
    <div class="water" tabindex="0" aria-label="唱片桌，单击封面浮起，再次单击下沉。键盘回车选择中心封面，加减键缩放。"><canvas class="display"></canvas><canvas class="spray"></canvas></div>
    <div class="shade"></div>
    <div class="pool-head">
      <button data-do="wall">‹　专辑墙</button>
      <button data-do="locate" hidden>回到当前</button>
      <button data-do="more" aria-label="更多选项" aria-expanded="false" aria-controls="pool-options">•••</button>
      <div id="pool-options" hidden>
        <button data-do="library">返回曲库</button>
        <button data-do="speed" aria-pressed="false">慢放浮沉</button>
        <button data-do="pause" aria-pressed="false">静止水面</button>
        <button data-do="replay">重演浮沉</button>
        <label class="depth"><span>水下</span><input type="range" min="0" max="1000" value="0" aria-label="手动控制唱片浮沉"><span>水面</span></label>
      </div>
    </div>
    <div class="current-track"></div>
    <div class="now" aria-live="polite"><div class="song"></div><div class="artist"></div><div class="verse"></div></div>
    <div class="transport">
      <button type="button" data-do="prev" aria-label="上一首"><svg viewBox="0 0 24 24"><path d="M5 5v14M19 5 8 12l11 7Z"/></svg></button>
      <button type="button" data-do="toggle" aria-label="播放"><svg viewBox="0 0 24 24"><path d="M6 4v16l13-8Z"/></svg></button>
      <button type="button" data-do="next" aria-label="下一首"><svg viewBox="0 0 24 24"><path d="M19 5v14M5 5l11 7-11 7Z"/></svg></button>
    </div>
  </div>
</div>`;
const root=parent.firstElementChild,phone=parent.id==="pool-phone";
const q=s=>root.querySelector(s),control=a=>q('[data-do='+a+']');
const field=q('.water'),display=q('.display'),sparks=q('.spray'),ctx=sparks.getContext('2d'),range=q('input');
const tau=Math.PI*2,clamp=(x,a=0,b=1)=>Math.max(a,Math.min(b,x)),mix=(a,b,t)=>a+(b-a)*t;
const smooth=(a,b,x)=>{let t=clamp((x-a)/(b-a));return t*t*(3-2*t)};
const rgb=h=>[1,3,5].map(n=>parseInt(h.slice(n,n+2),16)/255);
const rand=seed=>()=>{seed=(Math.imul(1664525,seed)+1013904223)>>>0;return seed/4294967296};
function sheet(size=512){const c=document.createElement('canvas');c.width=c.height=size;return c}
let generation=-1,serial=-1,count=1,current=-1,anchor=0,playing=false,idle=false;
let verse="";
let destroyed=false,shown=true,applying=false,lastPush=0,pushTimer;
const sender=Math.floor(Math.random()*2147483647);
const albums=[],covers=[],loaded=new Map(),loading=new Set();
const sample=sheet(12).getContext('2d',{willReadFrequently:true});
const hex=a=>'#'+a.map(x=>Math.round(clamp(x,0,255)).toString(16).padStart(2,'0')).join('');
function palette(c){
 sample.drawImage(c,0,0,12,12);
 const a=sample.getImageData(0,0,12,12).data;
 let sum=[0,0,0],total=0;
 for(let i=0;i<a.length;i+=4){
  let w=20+Math.max(a[i],a[i+1],a[i+2])-Math.min(a[i],a[i+1],a[i+2]);
  total+=w;for(let j=0;j<3;j++)sum[j]+=w*a[i+j]
 }
 const color=sum.map(v=>v/total);
 return [hex(color.map(x=>x*1.13+21)),hex(color.map(x=>x*.57+115)),hex(color.map(x=>x*.34+8))]
}
function sleeve(id,label){
 const c=sheet(label?256:80),g=c.getContext('2d'),h=(id*137+186)%360;
 const m=g.createLinearGradient(0,0,c.width,c.width);
 m.addColorStop(0,'hsl('+h+',38%,48%)');m.addColorStop(1,'hsl('+(h+52)+',50%,12%)');
 g.fillStyle=m;g.fillRect(0,0,c.width,c.width);
 g.translate(c.width/2,c.width/2);g.strokeStyle='#fff3';g.lineWidth=c.width*.009;
 for(let i=1;i<8;i++){g.beginPath();g.arc(0,0,c.width*(.05+i*.04),0,tau);g.stroke()}
 if(label){g.fillStyle='#fff';g.font='bold 18px MiSans,sans-serif';g.textAlign='center';g.fillText(label,0,98,218)}
 return c
}
function ensure(id){
 if(covers[id])return;
 covers[id]=sleeve(id);
 albums[id]=['','','',...palette(covers[id])]
}
function label(){
 const t=albums[selected?.id??nearest()?.id];if(!t)return;
 q('.verse').textContent=selected?.id===current?verse:'';
 q('.song').textContent=t[0];q('.artist').textContent=[t[1],t[2]].filter(Boolean).join('　/　');
 root.style.setProperty('--tint',rgb(t[4]).map(x=>Math.round(x*255)).join(','))
}
let wanted=[];
function requestTiles(){
 wanted=[...new Set([selected?.id,nextChoice?.id,...tiles.slice().sort((a,b)=>
  Math.hypot(a.x-width/2,a.y-height/2)-Math.hypot(b.x-width/2,b.y-height/2)).map(t=>t.id)].filter(Number.isInteger))];
 const keep=new Set(wanted);
 for(const id of Object.keys(covers).map(Number)){
  if(!keep.has(id)&&(!loaded.has(id)||loaded.size>88)){
   loaded.delete(id);delete covers[id];delete albums[id]
  }
 }
 for(const id of wanted)ensure(id);
 loadMore()
}
function loadMore(){
 if(destroyed||!shown||document.hidden||generation<0)return;
 for(const id of wanted){
  if(loading.size>=4)return;
  if(!loaded.has(id)&&!loading.has(id))loadArt(id,generation)
 }
}
async function loadArt(id,gen){
 loading.add(id);
 try{
  const d=await bridge.art(id,gen);
  if(destroyed||gen!==generation||!covers[id])return;
  const c=sheet(wanted.length>88 && id!==selected?.id ? 192 : 420),g=c.getContext('2d');
  let art=sleeve(id,d.title);
  if(d.src){
   const img=new Image();img.src=d.src;await img.decode();
   const size=Math.min(img.width,img.height);
   g.drawImage(img,(img.width-size)/2,(img.height-size)/2,size,size,0,0,c.width,c.height);art=c
  }
  if(destroyed||gen!==generation||!covers[id])return;
  covers[id]=art;albums[id]=[d.title,d.artist,d.album,...palette(art)];
  if(selected?.id===id)label();
  dirty=true;wake()
 }catch{}finally{
  if(gen===generation){if(covers[id])loaded.set(id,true);loading.delete(id);loadMore()}
 }
}
// Each two-by-two block has ten queue positions. Map the same tile on both screens,
// even if that tile is outside the phone viewport.
function tileFor(i,j,n){
 const small=(i+j)%2!==0;
 const dx=Math.abs(i%2),dy=Math.abs(j%2);
 const ordinal=Math.floor(i/2)*10+Math.floor(j/2)*37+(dx?(dy?5:1+n):dy?6+n:0);
 const [x,y]=project(2*i+(small?n%2-.5:0),2*j+(small?Math.floor(n/2)-.5:0));
 return {id:((anchor+ordinal)%count+count)%count,x,y,s:((small?1:2)-.085)*unit,key:i+','+j+(small?','+n:'')}
}
function byKey(key){
 const [i,j,n=0]=key.split(',').map(Number);
 return key&&[i,j,n].every(Number.isInteger)&&n>=0&&n<=3 ? tileFor(i,j,n):nearest()
}
const plane=sheet(),mist=sheet(),mask=sheet(),lens=sheet(640);
const P=plane.getContext('2d'),M=mist.getContext('2d');
let width=0,height=0,dpr=1,zoom=1,camX=0,camY=0,unit=150,angle=-.105;
let tiles=[],selected=null,dirty=true,progress=0,target=0,time=0,slow=false,paused=false,auto=false;
let nextChoice=null,stroke=0,wdir=1,spin=0,manual=false,phase=0;
const opts={duration:2.45,water:100,spread:100};
const reduce=matchMedia('(prefers-reduced-motion: reduce)').matches;
let cos=Math.cos(angle),sin=Math.sin(angle);
const center=()=>[width*.5,height*.5-19];
function project(x,y){let [cx,cy]=center();x=(x-camX)*unit;y=(y-camY)*unit;return [cx+x*cos-y*sin,cy+x*sin+y*cos]}
function toWorld(x,y){let [cx,cy]=center();x-=cx;y-=cy;return [(x*cos+y*sin)/unit+camX,(-x*sin+y*cos)/unit+camY]}
function layout(){
 unit=clamp(Math.min(width*.176,(height-50)*.285),97,202)*zoom;
 tiles=[];
 let gx=Math.round(camX/2),gy=Math.round(camY/2);
 const rx=Math.ceil((width+height*.11)/(4*unit))+1,ry=Math.ceil((height+width*.11)/(4*unit))+1;
 for(let j=gy-ry;j<=gy+ry;j++)for(let i=gx-rx;i<=gx+rx;i++){
  for(let n=0;n<((i+j)%2===0?1:4);n++){
   const t=tileFor(i,j,n),r=t.s*.62;
   if(t.x>-r&&t.y>-r&&t.x<width+r&&t.y<height+r)tiles.push(t)
  }
 }
 requestTiles();dirty=true
}
const nearest=()=>{const [x,y]=center();return tiles.reduce((a,b)=>!a||Math.hypot(x-b.x,y-b.y)<Math.hypot(x-a.x,y-a.y)?b:a,null)};
function tileAt(x,y){return tiles.find(t=>Math.abs((x-t.x)*cos+(y-t.y)*sin)<t.s/2&&Math.abs(-(x-t.x)*sin+(y-t.y)*cos)<t.s/2)}
function background(){
 P.setTransform(dpr,0,0,dpr,0,0);P.fillStyle='#093443';P.fillRect(0,0,width,height);
 let m=P.createLinearGradient(0,0,width,height);m.addColorStop(0,'#478988');m.addColorStop(.36,'#16455a');m.addColorStop(1,'#061b30');P.fillStyle=m;P.fillRect(0,0,width,height);
 for(const t of tiles){
  P.save();P.translate(t.x,t.y);P.rotate(angle);
  const h=t.s/2;
  if(t.key===selected?.key){
   bloom(P,0,0,t.s*.86,albums[t.id][5]+'d2')
  }else{
   P.shadowColor='#0014238a';P.shadowBlur=16*dpr;P.shadowOffsetY=9*dpr;P.fillStyle=albums[t.id][5];P.beginPath();P.roundRect(-h,-h,t.s,t.s,5);P.fill();P.clip();P.shadowBlur=0;P.shadowOffsetY=0;
   P.drawImage(covers[t.id],-h,-h,t.s,t.s)
  }
  P.restore();
 }
 M.setTransform(1,0,0,1,0,0);M.fillStyle='#0d3140';M.fillRect(0,0,mist.width,mist.height);M.filter='blur(5px)';M.drawImage(plane,0,0,mist.width,mist.height);M.filter='none';
 if(gpu)gpu.upload();dirty=false
}
function geometry(){
 const p=progress,t=selected||nearest(),travel=smooth(.02,.83,p),surface=smooth(.32,.91,p);
 const crest=Math.sin(Math.PI*smooth(.23,.95,p)),endY=(height-(phone?32:104))*.5;
 const maxSize=Math.max(80,Math.min(width*.87,(height-(phone?132:208))*.94,530))*opts.spread/100;
 const size=mix(t.s,maxSize,travel)+maxSize*(.044*crest-.032*Math.sin(tau*travel));
 return {x:mix(t.x,width*.5,travel),y:mix(t.y,endY,travel)-crest*20+surface*Math.sin(time*1.15)*3,
  size,rot:mix(angle,spin,travel),t,p,surface,travel,crest}
}
const frag=`
precision highp float;
varying vec2 v;
uniform vec2 res,pt;
uniform float side,rot,phase,level,hit,drift,ring,signDir,power;
uniform vec3 tone,warm,night;
uniform sampler2D pool,blurred,cleanTex;
float sat(float x){return clamp(x,0.,1.);}
float bell(float x){return exp(-x*x);}
float hash(vec2 p){vec3 q=fract(vec3(p.xyx)*vec3(.1031,.103,.0973));q+=dot(q,q.yzx+33.33);return fract((q.x+q.y)*q.z);}
vec2 fluid(vec2 a,float t){
 vec2 f=vec2(sin(a.y*1.8+a.x*.4+t),cos(a.x*1.7-a.y*.45+t*.79));
 f+=.54*sin(a*vec2(3.1,2.7)+a.yx*.77+f.yx+t*.65);
 f+=.18*cos(a.yx*vec2(7.9,6.8)+f*.95-t*1.2);
 return f;
}
void main(){
 vec2 px=v*res;
 float time=drift*.52;
 vec2 n=fluid(px/88.,time);
 vec2 rel=px-pt;
 vec2 axis=vec2(1.,1.14);
 vec2 dir=normalize(rel*axis+.001);
 float dist=length(rel*axis);
 float r=dist/(side*.5);
 float lens=length(rel)/(side*.5);
 float pulse=4.*ring*(1.-ring);
 float rippleD=dist-(side*(.25+.31*ring)+ring*min(res.x,res.y)*.53)+n.x*6.+n.y*2.;
 float wave=sin(rippleD*.173)*bell(rippleD/53.)*pulse;
 float second=cos((rippleD+49.)*.125)*bell((rippleD+59.)/60.)*pulse;
 float skin=bell((r-.94+n.y*.014)/.19);
 float slope=(wave+.45*second)*power;
 vec2 delta=n*(1.2+hit*3.3)+dir*(slope*10.+skin*hit*10.*signDir);
 vec2 uv=clamp(v+(delta+rel*.07*level)/res,.002,.998);
 vec3 orig=texture2D(pool,uv).rgb;
 vec3 haze=texture2D(blurred,uv).rgb;
 float shade=length((v-.5)*vec2(.96,1.1));
 float soft=smoothstep(.31,.8,shade)*.33;
 vec3 bg=mix(orig,haze,sat(soft+.86*level+.23*hit));
 vec3 light=mix(vec3(.13,.46,.49),tone,level);
 vec3 under=mix(vec3(.014,.102,.16),night*.47,level);
 vec3 air=mix(light,warm,smoothstep(.26,1.1,v.x+.5*v.y));
 bg=mix(bg*vec3(.91,1.,1.04),under,.20+level*.48);
 bg+=mix(vec3(.01,.078,.079),air*.25,level)*(.32+.68*(1.-v.y));
 bg+=tone*(.175*level*bell((lens-.78)/.74));
 float ray=sin((v.x+.4*v.y)*26.+time*.52+n.x*.26)+.64*sin((v.x+.36*v.y)*57.-time*.3+n.y*.14);
 float lightTop=pow(1.-v.y,2.)*(1.-v.x*.64);
 bg+=lightTop*vec3(.53,.91,.96)*(.215+.085*ray);
 float fil=1.-smoothstep(.0,.11,abs(sin(n.x*2.+n.y*1.4+time*.32)));
 bg+=vec3(.48,.89,.91)*fil*(.022+.049*lightTop)*power;
 bg*=1.-.58*smoothstep(.30,.85,shade);
 bg+=vec3(.70,.94,1.)*(.12*slope+.25*pow(max(0.,slope),4.)+.07*skin*hit);
 bg+=warm*.17*second*pulse;
 if(phase>.0){
  vec2 p=rel/(side*.5);
  float radius=length(p);
  float edge=radius+hit*(.022*n.x+.015*n.y)+slope*.022;
  float square=max(abs(p.x*cos(rot)+p.y*sin(rot)),abs(p.y*cos(rot)-p.x*sin(rot)));
  float shape=mix(square,edge,smoothstep(.06,.63,phase));
  float rise=smoothstep(.19,.85,phase);
  float waterline=length((p+vec2(.09,.16))*vec2(.91,1.08))+.035*n.y+.016*n.x+.072*p.x-1.45*rise;
  float wet=1.-smoothstep(-.09,.08,waterline);
  float boundary=bell(waterline/.047)*hit;
  float depth=1.-wet;
  float feather=mix(.008,.41,smoothstep(.13,.94,phase));
  float alpha=1.-smoothstep(1.-feather,1.+.026*level,shape);
  bg*=1.-.27*level*bell(length((p-vec2(.04,.45))*vec2(.93,1.05))/.95);
  if(alpha>.0){
   vec2 warp=delta*2./side*(1.-wet*.96)+dir*boundary*.026;
   vec2 u=(p+warp)*(1.+level*(.143*radius*radius-.063));
   u.y+=.078*hit*u.x*u.x;
   u=mat2(cos(rot),-sin(rot),sin(rot),cos(rot))*u;
   vec2 w=clamp(.5+.5*u,0.,1.);
   vec3 c=texture2D(cleanTex,w).rgb;
   float diff=smoothstep(.57,1.,radius)*level;
   vec2 b=vec2(.025*diff+.008*boundary,0.);
   vec3 blur=(texture2D(cleanTex,w+b).rgb+texture2D(cleanTex,w-b).rgb+texture2D(cleanTex,w+b.yx).rgb+texture2D(cleanTex,w-b.yx).rgb)*.25;
   c=mix(c,blur,diff*.9);
   c=mix(c,c*vec3(.87,.946,.996)+vec3(.005,.075,.092),depth*.86);
   c+=.04*level*c+.024*level*warm*bell(radius/.64);
   c+=vec3(.66,.94,1.)*(.23*boundary+.085*hit*fil+lightTop*.06);
   c-=.096*bell((waterline-.054)/.057)*hit;
   vec2 a=mat2(.79,.613,-.613,.79)*p;
   float glint=bell((a.y+.728-.52*a.x*a.x)/.098)*bell(a.x/.41);
   float bounce=bell((a.y-.76+.53*a.x*a.x)/.114)*bell((a.x-.13)/.38);
   c+=level*(vec3(.93,.99,1.)*.35*glint+warm*.24*bounce);
   c+=tone*bell((radius-.84)/.17)*.12*level;
   c=mix(mix(c*vec3(.91,1.,1.04),under,.20)+vec3(.01,.078,.079)*(.32+.68*(1.-v.y)),c,smoothstep(.0,.24,phase));
   bg=mix(bg,c,alpha);
  }
 }
 bg+=(hash(floor(gl_FragCoord.xy))-.5)*.015;
 gl_FragColor=vec4(bg,1.);
}`;
function setup(){
 const gl=display.getContext('webgl',{antialias:false,alpha:false,preserveDrawingBuffer:false,depth:false,stencil:false});
 if(!gl)return null;
 const program=gl.createProgram();
 function shader(type,source){const sh=gl.createShader(type);gl.shaderSource(sh,source);gl.compileShader(sh);if(!gl.getShaderParameter(sh,gl.COMPILE_STATUS))throw Error(gl.getShaderInfoLog(sh));gl.attachShader(program,sh)}
 shader(gl.VERTEX_SHADER,'attribute vec2 a; varying vec2 v; void main(){v=vec2(a.x*.5+.5,.5-a.y*.5);gl_Position=vec4(a,0.,1.);}');
 shader(gl.FRAGMENT_SHADER,frag);
 gl.linkProgram(program);if(!gl.getProgramParameter(program,gl.LINK_STATUS))throw Error(gl.getProgramInfoLog(program));gl.useProgram(program);
 const buffer=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,buffer);gl.bufferData(gl.ARRAY_BUFFER,new Float32Array([-1,-1,3,-1,-1,3]),gl.STATIC_DRAW);
 const a=gl.getAttribLocation(program,'a');gl.enableVertexAttribArray(a);gl.vertexAttribPointer(a,2,gl.FLOAT,false,0,0);
 const u={};'res pt side rot phase level hit drift ring signDir power tone warm night pool blurred cleanTex'.split(' ').forEach(k=>u[k]=gl.getUniformLocation(program,k));
 const textures=['pool','blurred','cleanTex'].map((key,i)=>{
  const tex=gl.createTexture();gl.activeTexture(gl.TEXTURE0+i);gl.bindTexture(gl.TEXTURE_2D,tex);
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_S,gl.CLAMP_TO_EDGE);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_T,gl.CLAMP_TO_EDGE);
  gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.LINEAR);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.LINEAR);gl.uniform1i(u[key],i);return tex
 });
 let printed=-1;
 return {upload(){
  gl.viewport(0,0,display.width,display.height);
  const art=covers[selected?.id??wanted[0]];
  [plane,mist,art].forEach((src,i)=>{
   if(i>=2&&printed===art)return;
   if(i===2)printed=art;
   gl.activeTexture(gl.TEXTURE0+i);gl.bindTexture(gl.TEXTURE_2D,textures[i]);gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,gl.RGBA,gl.UNSIGNED_BYTE,src)
  })
 },draw(o){
  gl.uniform2f(u.res,width,height);gl.uniform2f(u.pt,o.x,o.y);
  gl.uniform1f(u.side,o.size);gl.uniform1f(u.rot,o.rot);gl.uniform1f(u.phase,o.p);gl.uniform1f(u.level,o.surface);gl.uniform1f(u.hit,o.crest);gl.uniform1f(u.drift,time);gl.uniform1f(u.ring,stroke);gl.uniform1f(u.signDir,wdir);gl.uniform1f(u.power,opts.water*.01);
  const album=albums[o.t.id];gl.uniform3fv(u.tone,rgb(album[3]));gl.uniform3fv(u.warm,rgb(album[4]));gl.uniform3fv(u.night,rgb(album[5]));gl.drawArrays(gl.TRIANGLES,0,3)
 }};
}
let gpu;
try{gpu=setup()}catch(e){console.warn(e.message);gpu=null}
if(!gpu)display.hidden=true;
display.addEventListener('webglcontextlost',e=>{e.preventDefault();gpu=null;display.hidden=true;dirty=true;wake()});
display.addEventListener('webglcontextrestored',()=>{gpu=setup();display.hidden=!gpu;dirty=true;wake()});
const sprayRand=rand(19),dust=Array.from({length:84},()=>[sprayRand(),sprayRand(),sprayRand(),sprayRand()]);
const beads=Array.from({length:72},()=>[sprayRand()*tau,sprayRand(),sprayRand(),sprayRand()]);
function bloom(g,x,y,r,color){
 const b=g.createRadialGradient(x,y,0,x,y,r);b.addColorStop(0,color);b.addColorStop(1,color.slice(0,7)+'00');g.fillStyle=b;g.fillRect(x-r,y-r,2*r,2*r)
}
function fallback(o){
 const [,,,tone,warm,ink]=albums[o.t.id],g=ctx,s=o.size;
 g.save();g.fillStyle='#082636';g.fillRect(0,0,width,height);g.globalAlpha=.84-o.surface*.59;
 g.drawImage(plane,0,0,width,height);g.globalAlpha=.14+o.surface*.48;g.drawImage(mist,0,0,width,height);
 g.globalAlpha=.96;bloom(g,width*.16,-height*.14,height*.94,'#70e7ea56');
 if(o.p>.001){
  g.globalAlpha=o.surface;bloom(g,o.x,o.y,s*1.24,tone+'aa');bloom(g,o.x+s*.36,o.y-s*.18,s*.74,warm+'6c');
  const j=lens.getContext('2d'),u=mask.getContext('2d');
  j.clearRect(0,0,640,640);j.save();j.translate(320,320);j.rotate(o.rot);j.drawImage(covers[o.t.id],-315,-315,630,630);j.restore();
  j.save();j.globalCompositeOperation='destination-in';
  j.beginPath();j.roundRect(0,0,640,640,310*smooth(0,.6,o.p));j.fill();
  const m=j.createRadialGradient(320,320,0,320,320,320);
  m.addColorStop(0,'#fff');m.addColorStop(.60,'#fff');m.addColorStop(.83,'rgba(255,255,255,'+(1-o.surface*.46)+')');m.addColorStop(1,'rgba(255,255,255,'+(1-o.surface)+')');j.fillStyle=m;j.fillRect(0,0,640,640);j.restore();
  u.clearRect(0,0,512,512);const line=640*smooth(.23,.86,o.p);
  for(let n=0;n<640;n+=5){
   const d=(n-line)/46,z=Math.exp(-d*d)*o.crest;
   const wave=(Math.cos(d*2.7+time)*15*z+Math.sin(n*.038+time)*o.crest*3);
   u.drawImage(lens,0,n,640,5,wave,n*.8,512-wave*1.4,4.25)
  }
  u.save();u.globalCompositeOperation='source-atop';
  const radius=1+355*smooth(.19,.85,o.p),strip=u.createRadialGradient(233,218,Math.max(0,radius-25),233,218,radius+30);
  strip.addColorStop(0,'#ffeaff00');strip.addColorStop(.44,'rgba(213,255,255,'+o.crest*.54+')');strip.addColorStop(.58,'#11546978');strip.addColorStop(1,'#11546944');u.fillStyle=strip;u.fillRect(0,0,512,512);
  u.globalAlpha=o.surface;bloom(u,118,131,99,'#f5ffff9e');bloom(u,388,389,107,warm+'65');u.restore();
  g.globalAlpha=.88+.12*o.surface;g.drawImage(mask,o.x-s/2,o.y-s/2,s,s);
 }
 g.restore()
}
function effects(o){
 const g=ctx,h=o.size*.5;
 g.save();g.globalCompositeOperation='screen';
 if(stroke>0&&stroke<1){
  for(let k=0;k<4;k++){
   let r=h*(.34+.7*stroke)+stroke*Math.min(width,height)*.53-k*23;
   if(r<10)continue;
   const a=Math.sin(stroke*Math.PI)*(.68-k*.13)*opts.water*.01;
   g.save();g.translate(o.x,o.y);g.scale(1,.86);
   const band=g.createRadialGradient(0,0,r-9,0,0,r+6);band.addColorStop(0,'#c5ffff00');band.addColorStop(.57,'#cefcff00');band.addColorStop(.7,'#c4f6ffc4');band.addColorStop(.79,'#c1ebff44');band.addColorStop(1,'#87ccff00');
   g.globalAlpha=clamp(a*.6);g.fillStyle=band;g.fillRect(-r-7,-r-7,2*r+14,2*r+14);g.restore()
  }
  for(const [theta,v,f,delay] of beads){
   const t=clamp((stroke-delay*.21)*1.64),b=4*t*(1-t);
   if(!b)continue;
   const r=h*(.77+(.39+v*.56)*t),x=o.x+Math.cos(theta)*r,y=o.y+.83*r*Math.sin(theta)-(18+f*53)*b;
   g.globalAlpha=b*(.28+v*.65);g.fillStyle='#d3ffff';g.beginPath();g.arc(x,y,.38+1.65*f*f,0,tau);g.fill();
   if(f>.82){g.globalAlpha=b*.48;g.beginPath();g.arc(x+1,y+1,2.3+v*1.9,0,tau);g.strokeStyle='#bbf7ff';g.lineWidth=.65;g.stroke()}
  }
 }
 for(const [u,v,w,f] of dust){
  const x=u*width+Math.sin(.27*time+v*32)*13,y=((v-time*.009*w)%1+1)%1*height;
  g.globalAlpha=(.12+.32*f)*(.7+.3*Math.sin(time+u*42))*(1-o.surface*.3);
  g.fillStyle='#cefbff';g.beginPath();g.arc(x,y,.38+1.4*w*w,0,tau);g.fill()
 }
 if(o.p>.52&&o.t.id%4===2){
  for(let j=0;j<6;j++){
   let k=(time*.068+j*.163)%1;g.globalAlpha=.25*Math.sin(k*Math.PI)*o.surface;
   let x=(1.1-k)*width,y=.58*k*height+j*19;g.beginPath();g.moveTo(x,y);g.lineTo(x+36,y-15);g.strokeStyle='#fff0e4';g.lineWidth=1;g.stroke()
  }
 }
 if(o.surface>.02){
  const id=o.t.id;
  if([0,3,9,14,15].includes(id)){
   g.save();g.translate(o.x,o.y);g.rotate(o.rot);
   for(const [a,b,f,z] of dust){
    const v=.17+.47*b,x=(id===0?.103:id===15?-.33:.28)+Math.sin(a*69)*(.018+v*.21)+.03*Math.cos(time+f*88);
    g.globalAlpha=Math.pow(Math.max(0,Math.sin(time*1.75+z*125)),3)*.62*o.surface;
    g.fillStyle='#fff1c7';g.fillRect(h*x,h*v,2+f*8,.45+z)
   }
   g.restore()
  }
  if([1,4,11,12].includes(id))for(let j=0;j<26;j++){
   const [a,b,f,z]=dust[j],x=width*a+Math.sin(j+time*.32)*29,y=height*b+Math.cos(j+time*.25)*23;
   g.globalAlpha=(.08+.24*Math.pow(Math.sin(time*.41+j),4))*o.surface;
   bloom(g,x,y,4+13*f,albums[id][4]+'dd');
   if(j%4===1)bloom(g,x,y,50+f*20,albums[id][3]+'80')
  }
  if([5,8,13].includes(id))for(let j=0;j<20;j++){
   const [a,b,f,z]=dust[j],v=(b+time*(.019+.021*z))%1;
   g.save();g.translate(width*a+Math.cos(time*.33+v*7+j)*46,v*height);g.rotate(time*.52+f*41);
   g.globalAlpha=.53*o.surface*Math.sin(Math.PI*v);g.beginPath();g.ellipse(0,0,(f+1)*4,1+2*Math.abs(Math.sin(time*.78+a*52)),0,0,tau);g.fillStyle='#ffd7c8';g.fill();g.restore()
  }
 }
 g.restore()
}
let frame=0,last=0,queued=null;
function wake(){if(!destroyed&&generation>=0&&shown&&!frame&&!document.hidden&&tiles.length)frame=requestAnimationFrame(draw)}
function activate(){wake()}
root.addEventListener('pointerdown',activate,true);
root.addEventListener('keydown',activate,true);
function change(s){if(!s)return;selected=s;ensure(s.id);spin=0;dirty=true;label();requestTiles()}
function sync(){
 const pc=Math.round(progress*1000);
 if(range.valueAsNumber!==pc)range.value=pc;
 range.style.setProperty('--fraction',pc/10+'%');range.setAttribute('aria-valuetext','浮出 '+Math.round(pc/10)+'%');
 q('.now').style.opacity=smooth(.58,.95,progress);
 q('.current-track').style.opacity=1-smooth(.06,.39,progress);
 q('.now').style.transform='translateY('+(1-smooth(.6,1,progress))*15+'px)';
 refreshLocate()
}

function step(direction,tile){
 auto=false;manual=false;nextChoice=null;queued=null;
 if(direction&&(!selected||progress===0))change(tile||nearest());
 if(!direction&&progress===0){selected=null;dirty=true}
 if(!direction&&progress===1)spin=(spin+Math.PI)%tau-Math.PI;
 target=direction;wdir=direction?1:-1;phase=0;sync();activate();remember()
}
function choose(tile,play=true){
 if(!tile)return;
 if(play&&(tile.id!==current||idle))bridge.send({action:'pool-select',generation,index:tile.id});
 if(progress>.001&&selected?.key!==tile.key){step(0);nextChoice=tile;remember()}
 else step(progress>.001&&target===1?0:1,tile)
}

function draw(now){
 frame=0;if(!shown||destroyed||document.hidden||!tiles.length)return;
 if(last&&now-last<(target!==progress||manual||pointers.size||dirty?12:31)){wake();return}
 const dt=last?clamp((now-last)*.001,0,.18):.016;last=now;
 if(!paused&&!reduce){time+=dt;if(playing)spin+=dt*.063*smooth(.72,1,progress)}
 const duration=reduce?.52:opts.duration*(slow?2:1);
 if(!manual&&progress!==target){
  const prev=progress;progress=clamp(progress+Math.sign(target-progress)*dt/duration);
  const trigger=target===1?.315:.75;
  if((prev-trigger)*(progress-trigger)<=0&&phase===0){phase=1;stroke=.001;wdir=target?1:-1}
  if(progress===0){
   spin=0;selected=null;dirty=true;
   if(queued){const action=queued;queued=null;action()}
   if(nextChoice){change(nextChoice);nextChoice=null;target=1;progress=.0001;phase=0;wdir=1}
  }
  sync();
 }
 if(!manual&&stroke>0&&(progress===0||progress===1||progress!==target)){stroke+=dt/(duration*.69);if(stroke>=1)stroke=0}
 if(auto&&progress===target){auto=false;step(0,selected)}
 if(dirty)background();
 const o=geometry();
 ctx.setTransform(dpr,0,0,dpr,0,0);ctx.clearRect(0,0,width,height);
 if(gpu)gpu.draw(o);else fallback(o);effects(o);
 if(progress!==target&&!manual||stroke>0&&!manual&&(progress===0||progress===1)||(!paused&&!reduce)||dirty||auto)wake()
}
const pointers=new Map();
let press=null,pinch=null;
function scale(z,x,y,base){
 if(progress>.001)return;
 const anchor=base||toWorld(x,y);zoom=clamp(z,.54,1.72);layout();const after=toWorld(x,y);
 camX+=anchor[0]-after[0];camY+=anchor[1]-after[1];layout();sync();wake();remember(false)
}
function coords(e){let a=field.getBoundingClientRect();return [e.clientX-a.left,e.clientY-a.top]}
function gesture(){
 const [a,b]=Array.from(pointers.values());
 return [(a[0]+b[0])/2,(a[1]+b[1])/2,Math.max(1,Math.hypot(a[0]-b[0],a[1]-b[1]))]
}
field.onpointerdown=e=>{
 if(e.button>0)return;
 field.setPointerCapture(e.pointerId);const [x,y]=coords(e);pointers.set(e.pointerId,[x,y]);
 if(pointers.size===1)press={x,y,cx:camX,cy:camY,drag:false,p:progress};
 if(pointers.size===2){let [x,y,d]=gesture();pinch={d,z:zoom,anchor:toWorld(x,y),p:progress};press=null}
};
function scrub(p){
 if(!selected)change(nearest());
 manual=true;auto=false;queued=nextChoice=null;wdir=1;
 if(progress===1)spin=(spin+Math.PI)%tau-Math.PI;
 progress=target=clamp(p);stroke=clamp((progress-.315)/.685);
 if(progress===0){selected=null;dirty=true}
 sync();activate();remember(false)
}
field.onpointermove=e=>{
 if(!pointers.has(e.pointerId))return;
 const [x,y]=coords(e);pointers.set(e.pointerId,[x,y]);
 if(pinch&&pointers.size===2){let [mx,my,d]=gesture();if(pinch.p>.001)scrub(pinch.p+1.65*(d/pinch.d-1));else scale(pinch.z*d/pinch.d,mx,my,pinch.anchor);return}
 if(!press)return;
 const dx=x-press.x,dy=y-press.y;
 if(Math.hypot(dx,dy)<5&&!press.drag)return;
 press.drag=true;
 if(press.p>.001){scrub(press.p-dy/(height*.51));return}
 camX=press.cx-(dx*cos+dy*sin)/unit;camY=press.cy-(-dx*sin+dy*cos)/unit;layout();refreshLocate();wake();remember(false)
};
function end(e){
 if(!pointers.has(e.pointerId))return;pointers.delete(e.pointerId);
 if(e.type==='pointerup'&&press&&!press.drag&&!pinch){
  const {x,y}=press,o=geometry();
  if(progress>.001&&Math.hypot(x-o.x,y-o.y)<o.size*.53)step(0);
  else {const t=tileAt(x,y);if(t)choose(t);else if(progress>.001)step(0)}
 }else if((pinch?.p>.001||press?.drag&&press.p>.001)&&manual)step(progress>.58?1:0);
 else if(!pointers.size)remember();
 press=null;pinch=null
}
field.onpointerup=field.onpointercancel=field.onlostpointercapture=end;
field.addEventListener('wheel',e=>{
 e.preventDefault();
 if(progress>.001){if(e.deltaY>0&&target>0)step(0);return}
 scale(zoom*Math.exp(-clamp(e.deltaY,-180,180)*.0017),...coords(e));remember()
},{passive:false});
range.oninput=()=>scrub(range.valueAsNumber/1000);
range.onchange=()=>{manual=false;sync();remember();wake()};
function toggles(){
 control('speed').setAttribute('aria-pressed',String(slow));
 control('pause').setAttribute('aria-pressed',String(paused))
}
const options=q('#pool-options');
function menu(open){
 options.hidden=!open;
 control('more').setAttribute('aria-expanded',String(open))
}
function refreshLocate(){
 const away=anchor!==current||Math.hypot(camX,camY)>.75||Math.abs(zoom-1)>.01;
 control('locate').hidden=current<0||!away||progress>.01||target>0
}
function lift(){
 if(target>.49)step(0);else if(progress>.001)step(1);else choose(nearest())
}
const actions={
 more(){menu(options.hidden)},
 speed(){slow=!slow;toggles();remember()},
 pause(){paused=!paused;toggles();wake();remember()},
 replay(){menu(false);if(progress>.001){const t=selected;step(0);nextChoice=t;remember()}else{step(1,nearest());auto=true}},
 prev(){bridge.send({action:'previous'})},next(){bridge.send({action:'next'})},
 wall(){bridge.send({action:'wall'})},library(){bridge.send({action:'library'})},
 toggle(){bridge.send({action:'toggle'})},locate(){locate()}
};
root.addEventListener('pointerdown',e=>{
 if(options.hidden||options.contains(e.target)||control('more').contains(e.target))return;
 menu(false);
 // Closing the menu over a sleeve must not start a different song.
 if(field.contains(e.target))e.stopPropagation()
},true);
root.addEventListener('focusout',e=>{
 if(!options.hidden && !q('.pool-head').contains(e.relatedTarget))menu(false)
});
// Some touch browsers suppress the synthesized click immediately after a pan.
root.querySelectorAll('[data-do]').forEach(b=>{
 let touch,handled=-Infinity;
 const action=actions[b.dataset.do];
 b.onpointerdown=e=>{
  if(e.pointerType==='touch' && e.isPrimary)touch={id:e.pointerId,x:e.clientX,y:e.clientY}
 };
 b.onpointercancel=()=>touch=null;
 b.onpointerup=e=>{
  if(touch?.id!==e.pointerId)return;
  const start=touch;touch=null;handled=performance.now();
  if(!b.disabled && Math.hypot(e.clientX-start.x,e.clientY-start.y)<12)action()
 };
 b.onclick=e=>{if(e.detail===0||performance.now()-handled>650)action()};
});
root.addEventListener('keydown',e=>{
 if(e.key==='Escape'){
  if(!options.hidden){menu(false);control('more').focus()}
  else if(progress>0)step(0);
  return
 }
 if(e.target!==field)return;
 if(e.key==='Enter'||e.key===' '){e.preventDefault();lift()}
 if(e.key==='+'||e.key==='=')scale(zoom*1.18,...center());
 if(e.key==='-')scale(zoom/1.18,...center());
 if(e.key==='0')locate(false)
});
function resize(){
 width=field.clientWidth;height=field.clientHeight;
 if(!width||!height||generation<0)return;
 dpr=Math.min(1.7,devicePixelRatio||1,Math.sqrt(1250000/(width*height)));
 const key=selected?.key;
 for(let c of [display,sparks,plane]){c.width=Math.round(width*dpr);c.height=Math.round(height*dpr)}
 mist.width=Math.round(width*.42);mist.height=Math.round(height*.42);
 layout();if(key)selected=byKey(key);if(nextChoice)nextChoice=byKey(nextChoice.key);
 sync();wake()
}
function remember(immediate=true){
 if(applying||destroyed||generation<0)return;
 clearTimeout(pushTimer);
 const delay=65-(performance.now()-lastPush);
 if(!immediate&&delay>0){pushTimer=setTimeout(()=>remember(),delay);return}
 lastPush=performance.now();
 bridge.send({action:'pool-frame',generation,sender,x:camX,y:camY,z:zoom,anchor,
   key:(nextChoice||selected||nearest())?.key||'',level:nextChoice?1:target,slow,still:paused})
}
function locate(lift=true){
 if(current<0)return;
 const reset=()=>{
  anchor=current;camX=camY=0;zoom=1;selected=null;layout();sync();
  if(lift)step(1,nearest());else remember();wake()
 };
 if(progress>.001){step(0);queued=reset}else reset()
}
function update(data){
 if(!data?.count||destroyed||data.generation<generation)return;
 if(data.generation===generation&&data.serial<serial)return;
 const reset=data.generation!==generation, changed=current!==data.index;
 current=data.index;count=data.count;idle=data.idle;refreshLocate();
 if(reset){
  pointers.clear();pinch=press=null;clearTimeout(pushTimer);
  generation=data.generation;serial=-1;
  loading.clear();loaded.clear();covers.length=albums.length=0;
  selected=nextChoice=queued=null;manual=auto=false;progress=target=stroke=0;
  anchor=Math.max(0,current);camX=camY=0;zoom=1;resize()
 }
 if(reset||playing!==data.playing){
  playing=data.playing;control('toggle').setAttribute('aria-label',playing?'暂停':'播放');
  control('toggle').querySelector('path').setAttribute('d',playing?'M6 4h4v16H6zM14 4h4v16h-4z':'M6 4v16l13-8Z')
 }
 q('.current-track').textContent=[data.title,data.artist].filter(Boolean).join('　·　')||'轻点封面播放';
 verse=data.lyric||'';
 q('.verse').textContent=selected?.id===current?verse:'';
 const f=data.frame;
 if(data.serial>serial&&!pointers.size&&!manual){
  serial=data.serial;
  if(f&&f.sender!==sender){
   applying=true;
   try{
    clearTimeout(pushTimer);
    paused=f.still;slow=f.slow;toggles();
    camX=f.x;camY=f.y;zoom=f.z;anchor=f.anchor;
    layout();const tile=byKey(f.key);
    if(tile){
     ensure(tile.id);
     if(f.level>0&&f.level<1){change(tile);scrub(f.level);manual=false}
     else if(f.level===1&&progress>.001&&(selected?.key!==tile.key||selected.id!==tile.id)){step(0);nextChoice=tile}
     else step(f.level,tile);
     requestTiles()
    }
    sync();wake()
   }finally{applying=false}
   return
  }
 }
 if(changed&&!reset&&current>=0&&target===1&&(nextChoice||selected)?.id!==current&&!manual&&!pointers.size){
  const tile=tiles.find(t=>t.id===current);
  if(tile)choose(tile,false);else locate()
 }
}
// WebView2 can notify the host and document in either order on restore.
// Keep the two visibility signals independent and re-arm on either transition.
function visible(v){
 if(shown===v)return;
 shown=v;
 visibility()
}
function visibility(){
 cancelAnimationFrame(frame);frame=0;last=0;
 if(shown&&!document.hidden){dirty=true;loadMore();wake()}
}
document.addEventListener('visibilitychange',visibility);
const observer=new ResizeObserver(resize);observer.observe(field);
return {update,visible,dispose(){
 destroyed=true;observer.disconnect();document.removeEventListener('visibilitychange',visibility);
 clearTimeout(pushTimer);cancelAnimationFrame(frame);root.remove();
 display.getContext('webgl')?.getExtension('WEBGL_lose_context')?.loseContext()
}};
}
