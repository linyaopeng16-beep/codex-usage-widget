// Windows adapter. Forward only usage, model and timing records to the local Python reader.
const fs = require('node:fs');
const zlib = require('node:zlib');
const { pipeline } = require('node:stream/promises');
const { once } = require('node:events');

// Inspect the start of a log line first. Skip image/tool output bodies entirely.
function keep(line) {
  const head = line.subarray(0, 512).toString('utf8');
  const type = /"type"\s*:\s*"([^"]+)"/.exec(head)?.[1];
  const time = /"timestamp"\s*:\s*"([0-9T:.+Z-]+)"/.exec(head)?.[1];
  if (!time) return;
  if (type === 'response_item' || type === 'event_msg') {
    const action = /"payload"\s*:\s*\{\s*"type"\s*:\s*"([^"]+)"/.exec(head)?.[1];
    if (action === 'message' && /"role"\s*:\s*"(user|assistant)"/.test(head.split('"content"')[0])) {
      return {time, metric: 'message'};
    }
    if (['function_call_output','custom_tool_call_output','tool_search_output','mcp_tool_call_end',
         'turn_aborted','task_started','user_message'].includes(action)) {
      return {timestamp:time, type, payload:{type:action}};
    }
    if (action !== 'token_count' && action !== 'task_complete') return;
  } else if (!['token_usage_record','turn_context','session_meta'].includes(type)) return;
  const p = JSON.parse(line).payload;
  if (type === 'session_meta') return {timestamp:time,type,payload:{id:p.id,originator:p.originator}};
  if (type === 'turn_context') return {timestamp:time,type,payload:{model:p.model}};
  if (type === 'token_usage_record') {
    const {model,response_id,turn_id,usage} = p;
    return {timestamp:time,type,payload:{model,response_id,turn_id,usage}};
  }
  if (p.type === 'task_complete') return {time,metric:'turn',ttft:p.time_to_first_token_ms,ms:p.duration_ms};
  if (p.type === 'token_count') return {timestamp:time,type,payload:{type:p.type,info:p.info}};
}

async function scan(source) {
  let parts = [], batch = '', bad = 0;
  for await (const chunk of source) {
    let start = 0, end;
    while ((end = chunk.indexOf(10, start)) >= 0) {
      const part = chunk.subarray(start,end);
      const line = parts.length ? Buffer.concat([...parts,part]) : part;
      start = end+1;
      parts = [];
      try {
        const item = keep(line);
        if (item) batch += JSON.stringify(item)+'\n';
      } catch { bad++; }
      if (batch.length > 65536) {
        if (!process.stdout.write(batch)) await once(process.stdout,'drain');
        batch = '';
      }
    }
    if (start < chunk.length) parts.push(chunk.subarray(start));
  }
  if (parts.length) {
    try { const item = keep(Buffer.concat(parts)); if (item) batch += JSON.stringify(item)+'\n'; }
    catch { bad++; }
  }
  process.stdout.write(batch+JSON.stringify({end:true,bad})+'\n');
}

async function main() {
  const paths = JSON.parse(fs.readFileSync(0,'utf8'));
  for (const file of paths) {
    try {
      const input = fs.createReadStream(file,{highWaterMark:262144});
      if (file.endsWith('.zst')) await pipeline(input,zlib.createZstdDecompress({chunkSize:262144}),scan);
      else await pipeline(input,scan);
    } catch (err) {
      process.stdout.write(JSON.stringify({end:true,error:err.code || 'read'})+'\n');
    }
  }
}
main().catch(() => { process.exitCode = 1; });
