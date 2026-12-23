import {isIPv4} from 'node:net';
import {networkInterfaces} from 'node:os';
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {startFtp} from './ftp.mjs';
import {pipeline} from 'node:stream/promises';

const root = fileURLToPath(new URL('./Data',import.meta.url));
function readSettings(dir) {
  for (;;) {
    const file = path.join(dir, 'Repository.config');
    if (fs.existsSync(file)) {
      const settings = new Map();
      for (const line of fs.readFileSync(file, 'utf8').split(/\r?\n/)) {
        const i = line.indexOf('=');
        if (i > 0) settings.set(line.slice(0,i).trim(), line.slice(i+1).trim());
      }
      return {settings,file};
    }
    if (dir === path.dirname(dir)) throw Error('Repository.config not found');
    dir = path.dirname(dir);
  }
}
const {settings,file:configFile} = readSettings(path.dirname(root));
const host = settings.get('LanIP');
function addressError() {
  console.error('启动失败，LanIP 未配置或无法绑定到本机网络接口。');
  console.error('当前 LanIP =', host || '(空)');
  console.error('本机 IPv4 地址');
  const addresses = Object.entries(networkInterfaces()).flatMap(([name, entries]) =>
    entries.filter(a => isIPv4(a.address) && !a.internal).map(a => '  '+a.address+'  '+name));
  console.error(addresses.join('\n') || '  未发现可用的局域网地址，请检查网络连接。');
  console.error('请在以下文件中将 LanIP 改为本机局域网地址，然后重新启动服务。\n'+configFile);
  process.exit(1);
}
if (!host || !isIPv4(host) || host === '0.0.0.0') addressError();
function portNumber(arg, key) {
  const value = Number(arg ?? settings.get(key));
  if (!Number.isInteger(value) || value < 1 || value > 65535) throw Error('Missing or invalid '+key);
  return value;
}
const port = portNumber(process.argv[2], 'DownloadPort');
const ftpPort = portNumber(process.argv[3], 'FtpPort');
if (port === ftpPort) throw Error('DownloadPort and FtpPort must differ');
fs.mkdirSync(root,{recursive:true});
if(fs.lstatSync(root).isSymbolicLink()) throw Error('Data 不能是链接');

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
    if (req.headers.host!==host+':'+port && !(port===80 && req.headers.host===host)) return send(403,'Invalid host');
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
function listenError(protocol, port, error) {
  if (error.code === 'EADDRNOTAVAIL') addressError();
  console.error(protocol, host+':'+port, error.code === 'EADDRINUSE' ? '端口已占用' : error.message);
  process.exit(1);
}
startFtp(root,resolveFile,ftpPort,host).on('error', e=>listenError('FTP',ftpPort,e));
server.on('error', e=>listenError('HTTP',port,e));
server.listen(port,host,()=>console.log('http://'+host+':'+port,root));
