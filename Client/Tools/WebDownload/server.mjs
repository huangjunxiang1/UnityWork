import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {startFtp} from './ftp.mjs';
import {pipeline} from 'node:stream/promises';

const root = fileURLToPath(new URL('./WebRoot',import.meta.url));
const port = Number(process.argv[2] || 8091);
fs.mkdirSync(root,{recursive:true});
if(fs.lstatSync(root).isSymbolicLink()) throw Error('WebRoot 不能是链接');

function resolveFile(key,staged=false) {
  let file=root;
  for(const part of key.split('/')) {
    if(!part) continue;
    if(part.startsWith('.') && !(staged && /^\.rpc-[a-f0-9]{32}(\.bak)?$/.test(part))) return null;
    if(/[. ]$|[<>:"\\|?*\x00-\x1f]|^(con|prn|aux|nul|com\d|lpt\d)(\.|$)/i.test(part)) return null;
    file=path.join(file,part);
    if(fs.lstatSync(file,{throwIfNoEntry:false})?.isSymbolicLink()) return null;
  }
  return file;
}

function entries(folder) {
  if(!fs.existsSync(folder)) return [];
  return fs.readdirSync(folder,{withFileTypes:true}).filter(e=>!e.name.startsWith('.') && !e.isSymbolicLink());
}

function catalog(folder=root,prefix='',files=[]) {
  for(const entry of entries(folder)) {
    const key=prefix+'/'+entry.name;
    if(entry.isDirectory()) catalog(path.join(folder,entry.name),key,files);
    else if(entry.isFile()) files.push(key);
  }
  return files;
}

const server=http.createServer(async(req,res)=>{
  const send=(code,text,type='text/plain; charset=utf-8')=>{
    res.writeHead(code,{'Content-Type':type});res.end(text);
  };
  res.setHeader('Cache-Control','no-store');
  res.setHeader('X-Content-Type-Options','nosniff');
  try {
    if (req.headers.host!=='127.0.0.1:'+port && req.headers.host!=='localhost:'+port) return send(403,'Invalid host');
    const key=decodeURIComponent(req.url.split('?')[0]);
    if (!['GET','HEAD'].includes(req.method)) return send(405,'Read only');
    if (key==='/') return send(200,fs.readFileSync(new URL('./index.html',import.meta.url)),'text/html; charset=utf-8');
    if (key==='/api/files') return send(200,JSON.stringify({files:catalog()}),'application/json');
    const file=resolveFile(key);
    if(!file) return send(400,'Invalid path');
    if(key.endsWith('/main.json') && !fs.existsSync(file)) return send(200,JSON.stringify({open:true,app:'0.0.0',text:''}),'application/json');
    if(!fs.statSync(file,{throwIfNoEntry:false})?.isFile()) return send(404,'Resource not found');
    const size=fs.statSync(file).size;
    let start=0,end=size-1;
    const range=req.headers.range;
    if (range) {
      const m=/^bytes=(\d*)-(\d*)$/.exec(range);
      if (m && (m[1] || m[2])) {
        start=m[1]?Number(m[1]):Math.max(0,size-Number(m[2]));
        if (m[1] && m[2]) end=Math.min(end,Number(m[2]));
      } else start=size;
      if (start>end) {res.setHeader('Content-Range','bytes */'+size);return send(416,'Invalid range');}
      res.setHeader('Content-Range','bytes '+start+'-'+end+'/'+size);
    }
    res.writeHead(range?206:200,{'Content-Type':'application/octet-stream','Accept-Ranges':'bytes','Content-Length':end-start+1});
    if (!size || req.method==='HEAD') return res.end();
    await pipeline(fs.createReadStream(file,{start,end}),res);
  } catch(e) {
    if (!res.headersSent) send(e instanceof URIError?400:500,'Download failed');
    else res.destroy();
  }
});
startFtp(root,resolveFile,Number(process.argv[3] || 2121));
server.listen(port,'127.0.0.1',()=>console.log('http://127.0.0.1:'+port,root));
