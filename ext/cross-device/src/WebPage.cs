using System;
using System.Text;

namespace SuperClip.Sync
{
    // The page served to the phone. Single file, no external assets, works offline on the LAN.
    internal static class WebPage
    {
        public static string Build(string token, int ttlMs)
        {
            string ttlText = ttlMs >= 60000 && ttlMs % 60000 == 0
                ? (ttlMs / 60000) + " 分钟"
                : Math.Max(1, ttlMs / 1000) + " 秒";
            return Template
                .Replace("{{TOKEN}}", token)
                .Replace("{{TTL_MS}}", ttlMs.ToString())
                .Replace("{{TTL_TEXT}}", ttlText);
        }

        private const string Template = @"<!doctype html>
<html lang='zh-CN'>
<head>
<meta charset='utf-8'>
<meta name='viewport' content='width=device-width,initial-scale=1,viewport-fit=cover'>
<meta name='theme-color' content='#18191c'>
<title>超级剪切板 · 跨设备</title>
<style>
:root{color-scheme:dark}
*{box-sizing:border-box}
html,body{margin:0;padding:0;background:#18191c;color:#ecedf2;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI','PingFang SC','Microsoft YaHei',sans-serif}
main{max-width:640px;margin:0 auto;padding:18px 14px 40px}
h1{font-size:20px;margin:0 0 4px;display:flex;align-items:center;gap:8px}
h1 .tag{font-size:12px;font-weight:500;color:#93c5fd;background:#1e3a5f;border-radius:999px;padding:2px 8px}
.sub{color:#8b93a1;font-size:13px;margin:0 0 14px}
.card{background:#22242a;border:1px solid #33363d;border-radius:14px;padding:12px}
textarea{width:100%;min-height:120px;resize:vertical;background:#18191c;color:#ecedf2;border:1px solid #3a3e46;border-radius:10px;padding:10px;font-size:16px;line-height:1.5;outline:none}
textarea:focus{border-color:#60a5fa}
button{border:0;border-radius:10px;padding:10px 14px;font-size:15px;cursor:pointer}
#send{width:100%;margin-top:10px;background:#3b82f6;color:#fff;font-weight:600}
#send:disabled{opacity:.5}
.msg{font-size:13px;min-height:18px;margin:8px 0 0;color:#8b93a1}
.msg.ok{color:#4ade80}.msg.err{color:#f87171}.msg.warn{color:#fbbf24}
h2{font-size:15px;margin:20px 0 8px;display:flex;align-items:center;gap:8px}
.state{margin-left:auto;font-size:12px;color:#8b93a1;display:flex;align-items:center;gap:6px;font-weight:400}
.dot{width:8px;height:8px;border-radius:50%;background:#555;display:inline-block}
.dot.on{background:#4ade80}.dot.off{background:#f87171}
.item{background:#22242a;border:1px solid #33363d;border-radius:12px;padding:10px 12px;margin-bottom:10px}
.txt{white-space:pre-wrap;word-break:break-word;font-size:15px;line-height:1.5;max-height:180px;overflow:auto}
.bar{display:flex;align-items:center;gap:10px;margin-top:8px}
.copy{background:#2f333c;color:#ecedf2;font-size:13px;padding:6px 12px;border-radius:8px}
.ttl{font-size:12px;color:#8b93a1}
.empty{color:#8b93a1;font-size:14px;text-align:center;padding:18px 0;margin:0}
.hint{color:#6b7280;font-size:12px;line-height:1.6;margin-top:16px}
</style>
</head>
<body>
<main>
<h1>超级剪切板 <span class='tag'>跨设备</span></h1>
<p class='sub'>手机 ⇄ 电脑 · 局域网直连 · 内容 {{TTL_TEXT}} 后自动消失</p>
<section class='card'>
<textarea id='ta' placeholder='在这里粘贴或输入要发到电脑的文字…'></textarea>
<button id='send'>发送到电脑</button>
<p id='msg' class='msg'></p>
</section>
<h2>电脑剪贴板 <span class='state'><span id='dot' class='dot'></span><span id='state'>连接中…</span></span></h2>
<div id='items'><p class='empty'>等电脑复制点东西…</p></div>
<p class='hint'>提示：文字只在电脑内存里保留 {{TTL_TEXT}}，电脑端程序关闭即全部消失；请勿在本页发送密码等敏感内容。手机与电脑需在同一 Wi-Fi / 局域网。</p>
</main>
<script>
var TOKEN = '{{TOKEN}}';
function $(id){return document.getElementById(id);}
function api(path){return path + (path.indexOf('?')>=0 ? '&' : '?') + 't=' + encodeURIComponent(TOKEN);}
function msg(t,cls){var el=$('msg');el.textContent=t;el.className='msg '+(cls||'');}
function send(){
  var ta=$('ta');var text=ta.value;
  if(!text || !text.trim()){msg('先输入或粘贴点内容','warn');return;}
  $('send').disabled=true;
  fetch(api('/api/send'),{method:'POST',headers:{'Content-Type':'text/plain;charset=utf-8'},body:text})
    .then(function(r){ if(!r.ok) throw new Error('HTTP '+r.status); return r.json(); })
    .then(function(){ msg('已发送到电脑 ✓','ok'); ta.value=''; refresh(); })
    .catch(function(e){ msg('发送失败：'+e.message,'err'); })
    .then(function(){ $('send').disabled=false; });
}
function copyText(t){
  if(navigator.clipboard && window.isSecureContext){ return navigator.clipboard.writeText(t); }
  return new Promise(function(res,rej){
    try{
      var ta=document.createElement('textarea');
      ta.value=t;ta.style.position='fixed';ta.style.top='0';ta.style.opacity='0';
      document.body.appendChild(ta);ta.focus();ta.select();
      var ok=document.execCommand('copy');
      document.body.removeChild(ta);
      if(ok) res(); else rej(new Error('copy blocked'));
    }catch(e){ rej(e); }
  });
}
function fmt(ms){var s=Math.max(0,Math.round(ms/1000));return s>=60 ? (Math.floor(s/60)+' 分 '+(s%60)+' 秒') : (s+' 秒');}
function render(items){
  var box=$('items');
  while(box.firstChild) box.removeChild(box.firstChild);
  if(!items || !items.length){
    var p=document.createElement('p');p.className='empty';p.textContent='等电脑复制点东西…';box.appendChild(p);return;
  }
  for(var i=0;i<items.length;i++){
    (function(it){
      var card=document.createElement('div');card.className='item';
      var txt=document.createElement('div');txt.className='txt';txt.textContent=it.text;
      var bar=document.createElement('div');bar.className='bar';
      var btn=document.createElement('button');btn.className='copy';btn.textContent='复制';
      btn.onclick=function(){ copyText(it.text).then(function(){btn.textContent='已复制';setTimeout(function(){btn.textContent='复制';},1200);})
        .catch(function(){btn.textContent='请长按文本复制';}); };
      var ttl=document.createElement('span');ttl.className='ttl';ttl.textContent='剩余 '+fmt(it.remainMs);
      bar.appendChild(btn);bar.appendChild(ttl);
      card.appendChild(txt);card.appendChild(bar);
      box.appendChild(card);
    })(items[i]);
  }
}
function refresh(){
  fetch(api('/api/items')).then(function(r){ if(!r.ok) throw new Error('HTTP '+r.status); return r.json(); })
    .then(function(d){
      $('dot').className='dot on';$('state').textContent='已连接电脑';
      render(d.items);
    })
    .catch(function(){
      $('dot').className='dot off';$('state').textContent='未连接（电脑端已关闭或不在同一 Wi-Fi）';
    });
}
$('send').onclick=send;
$('ta').addEventListener('keydown',function(e){ if((e.ctrlKey||e.metaKey) && e.key==='Enter'){ e.preventDefault(); send(); } });
document.addEventListener('visibilitychange',function(){ if(!document.hidden) refresh(); });
refresh();
setInterval(function(){ if(!document.hidden) refresh(); }, 1500);
</script>
</body>
</html>
";
    }
}
