import net from 'node:net';
import fs from 'node:fs';
import path from 'node:path';
import {pipeline} from 'node:stream/promises';

// Only the passive FTP commands used by BuildTransfer. No remote login or shell access.
export function startFtp(root,resolveFile,port,host) {
  const user=process.env.LOCAL_FTP_USER || 'unity';
  const password=process.env.LOCAL_FTP_PASS || 'local';
  return net.createServer(socket=>{
    let cwd=root,login='',authorized=false,renameFrom,listener,data,accept;
    let buffer='',queue=Promise.resolve();
    const reply=line=>socket.write(line+'\r\n');
    function reset(){
      listener?.close(); listener=null;
      data?.destroy(); data=null;
      accept=null;
    }
    function locate(arg){
      const relative=arg.startsWith('/') ? arg : path.relative(root,cwd).split(path.sep).join('/')+'/'+arg;
      const file=resolveFile(relative,true);
      if(!file) throw Error('Invalid path');
      return file;
    }
    async function passive(extended){
      reset();
      listener=net.createServer();
      const server=listener;
      await new Promise((ok,fail)=>{
        server.once('error',fail);
        server.listen(0,host,ok);
      });
      const p=server.address().port;
      accept=new Promise(ok=>server.on('connection',s=>{
        if (s.remoteAddress !== socket.remoteAddress || data) return s.destroy();
        server.close();
        s.on('error',()=>{}).setTimeout(60000,()=>s.destroy());
        data=s;ok(s);
      }));
      reply(extended?'229 Entering Extended Passive Mode (|||'+p+'|)':
        '227 Entering Passive Mode ('+host.replaceAll('.',',')+','+(p>>8)+','+(p&255)+')');
    }
    async function transfer(operation){
      if(!accept) return reply('425 Use PASV');
      reply('150 Opening data connection');
      let timer;
      try{
        const stream=await Promise.race([accept,new Promise((_,fail)=>{timer=setTimeout(fail,15000)})]);
        clearTimeout(timer);
        await operation(stream);
        reply('226 Transfer complete');
      }finally{clearTimeout(timer);reset()}
    }
    async function command(line){
      const [verb,arg='']=line.split(/ (.*)/s);
      const cmd=verb.toUpperCase();
      if(cmd==='QUIT') return socket.end('221 Goodbye\r\n');
      if(cmd==='USER'){login=arg;authorized=false;return reply('331 Password required')}
      if(cmd==='PASS'){authorized=login===user && arg===password;return reply(authorized?'230 Logged in':'530 Login failed')}
      if(!authorized)return reply('530 Login required');
      switch(cmd){
        case 'SYST':return reply('215 UNIX Type: L8');
        case 'FEAT':return reply('211-Features\r\n UTF8\r\n EPSV\r\n211 End');
        case 'TYPE':case 'OPTS':case 'NOOP':return reply('200 OK');
        case 'PWD':return reply('257 "/'+path.relative(root,cwd).split(path.sep).join('/')+'"');
        case 'CWD':{
          const dir=locate(arg);
          if(!fs.statSync(dir).isDirectory())throw Error();
          cwd=dir;return reply('250 Directory changed');
        }
        case 'PASV':case 'EPSV':return passive(cmd==='EPSV');
        case 'MKD':fs.mkdirSync(locate(arg));return reply('257 Directory created');
        case 'LIST':return transfer(async stream=>{
          const dir=locate(arg);
          const lines=fs.readdirSync(dir,{withFileTypes:true}).filter(e=>!e.isSymbolicLink()).map(e=>{
            const size=fs.statSync(path.join(dir,e.name)).size;
            return (e.isDirectory()?'d':'-')+'rwxr-xr-x 1 unity unity '+size+' Jan 01 2025 '+e.name+'\r\n';
          });
          await new Promise((ok,fail)=>stream.once('error',fail).end(lines.join(''),ok));
        });
        case 'RETR':return transfer(async stream=>{
          const file=locate(arg);
          if(path.basename(file).startsWith('.') || !fs.statSync(file).isFile())throw Error('Expected regular file');
          await pipeline(fs.createReadStream(file),stream);
        });
        case 'STOR':return transfer(async stream=>{
          const file=locate(arg);
          if(!/^\.release-[a-f0-9]{32}$/.test(path.basename(file)))throw Error('Expected staged file');
          await pipeline(stream,fs.createWriteStream(file,{flags:'wx'}));
        });
        case 'RNFR':{
          const file=locate(arg);
          if(!fs.statSync(file).isFile())throw Error();
          renameFrom=file;return reply('350 Ready for destination');
        }
        case 'RNTO':{
          const from=renameFrom;renameFrom=null;
          const to=locate(arg);
          if(!from || path.dirname(from)!==path.dirname(to))throw Error();
          fs.renameSync(from,to);return reply('250 Renamed');
        }
        case 'DELE':{
          const file=locate(arg);
          if(!path.basename(file).startsWith('.release-'))throw Error();
          fs.unlinkSync(file);return reply('250 Removed');
        }
        default:return reply('502 Unsupported command');
      }
    }
    socket.setEncoding('utf8').setTimeout(120000,()=>socket.destroy());
    socket.on('close',reset).on('error',()=>{}).on('data',chunk=>{
      buffer+=chunk;
      if(buffer.length>16384)return socket.destroy();
      let end;
      while((end=buffer.indexOf('\n'))>=0){
        const line=buffer.slice(0,end).replace(/\r$/,'');
        buffer=buffer.slice(end+1);
        queue=queue.then(()=>{if(!socket.destroyed)return command(line)}).catch(()=>{reset();reply('550 File unavailable')});
      }
    });
    reply('220 Local Unity FTP');
  }).listen(port,host,()=>console.log('ftp://'+host+':'+port));
}
