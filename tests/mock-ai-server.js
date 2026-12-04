// Fake Claude API and fake local (OpenAI-compatible) AI server, used only by tests/e2e.js.
const http = require('http');
const fs = require('fs');
const log = [];
function json(res, obj) { res.writeHead(200, {'content-type':'application/json'}); res.end(JSON.stringify(obj)); }
let claudeCalls = 0, localCalls = 0;
const server = http.createServer((req, res) => {
  let body = '';
  req.on('data', c => body += c);
  req.on('end', () => {
    const b = body ? JSON.parse(body) : null;
    log.push({ url: req.url, headers: req.headers, body: b });
    fs.writeFileSync(process.env.MOCK_LOG, JSON.stringify(log, null, 1));
    if (req.url.startsWith('/v1/messages')) {
      // What the real API answers when a request is over its size limit.
      if (JSON.stringify(b.messages.at(-1)).includes('pretend this chat is too big')) {
        res.writeHead(413, {'content-type':'application/json'});
        return res.end(JSON.stringify({ type: 'error', error: { type: 'request_too_large', message: 'Request exceeds the maximum allowed number of bytes.' } }));
      }
      claudeCalls++;
      const base = { id: 'msg_'+claudeCalls, type: 'message', role: 'assistant', model: b.model, usage: { input_tokens: 10, output_tokens: 10 } };
      if (claudeCalls === 1) return json(res, { ...base, stop_reason: 'tool_use', content: [
        { type: 'thinking', thinking: '', signature: 'sig' },
        { type: 'text', text: 'Painting a sunset sky first.' },
        { type: 'tool_use', id: 'tu1', name: 'draw_gradient', input: { type: 'linear', start: [0,0], end: [0,600], stops: [{offset:0,color:'#ff7e5f'},{offset:1,color:'#feb47b'}] } },
        { type: 'tool_use', id: 'tu2', name: 'draw_ellipse', input: { center_x: 400, center_y: 420, radius_x: 90, radius_y: 90, fill: 'gold' } },
        { type: 'tool_use', id: 'tu3', name: 'view_canvas', input: {} } ] });
      if (claudeCalls === 2) return json(res, { ...base, stop_reason: 'tool_use', content: [
        { type: 'tool_use', id: 'tu4', name: 'draw_rectangle', input: { x: 0, y: 450, width: 800, height: 150, fill: 'notacolor' } },
        { type: 'tool_use', id: 'tu5', name: 'draw_path', input: { d: 'M 0 450 Q 200 420 400 450 T 800 450 L 800 600 L 0 600 Z', fill: '#1e3c72' } } ] });
      return json(res, { ...base, stop_reason: 'end_turn', content: [{ type: 'text', text: 'I drew a sunset over the sea.' }] });
    }
    if (req.url === '/v1/models') return json(res, { data: [{ id: 'mock-model' }, { id: 'qwen-test' }] });
    if (req.url === '/v1/chat/completions') {
      localCalls++;
      if (localCalls === 1) return json(res, { choices: [{ message: { role: 'assistant', content: '', tool_calls: [
        { id: 'c1', type: 'function', function: { name: 'draw_rectangle', arguments: JSON.stringify({ x: 10, y: 10, width: "100", height: 50, fill: 'green' }) } },
        { id: 'c2', type: 'function', function: { name: 'view_canvas', arguments: '{}' } },
        { id: 'c3', type: 'function', function: { name: 'draw_ellipse', arguments: '{bad json' } } ] } }] });
      return json(res, { choices: [{ message: { role: 'assistant', content: 'Added a green box.' } }] });
    }
    res.writeHead(404); res.end('{}');
  });
});
server.listen(Number(process.env.MOCK_PORT), () => console.log('mock up'));
