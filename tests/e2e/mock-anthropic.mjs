// Scripted stand-in for the Anthropic Messages API: the first answer is one Bash call, the next one ends the turn.
// Usage: node mock-anthropic.mjs <port> <shell command> [tool name]
import { createServer } from 'node:http';

const [port, command, tool = 'Bash'] = process.argv.slice(2);

function answer(request) {
  const last = JSON.stringify(request.messages.at(-1));
  const call = request.tools?.some(t => t.name === tool) && !last.includes('"tool_result"');
  return call
    ? { type: 'tool_use', id: 'toolu_mock', name: tool, input: { command, description: 'Create a file' } }
    : { type: 'text', text: 'All done.' };
}

function events(model, block) {
  const call = block.type === 'tool_use';
  return [
    ['message_start', { message: { id: 'msg_mock', type: 'message', role: 'assistant', model, content: [], stop_reason: null, stop_sequence: null, usage: { input_tokens: 10, output_tokens: 1 } } }],
    ['content_block_start', { index: 0, content_block: call ? { ...block, input: {} } : { type: 'text', text: '' } }],
    ['content_block_delta', { index: 0, delta: call ? { type: 'input_json_delta', partial_json: JSON.stringify(block.input) } : { type: 'text_delta', text: block.text } }],
    ['content_block_stop', { index: 0 }],
    ['message_delta', { delta: { stop_reason: call ? 'tool_use' : 'end_turn', stop_sequence: null }, usage: { output_tokens: 5 } }],
    ['message_stop', {}],
  ].map(([type, data]) => `event: ${type}\ndata: ${JSON.stringify({ type, ...data })}\n\n`).join('');
}

createServer(async (req, res) => {
  let body = '';
  for await (const chunk of req) body += chunk;
  console.log(req.method, req.url);
  const json = value => res.writeHead(200, { 'content-type': 'application/json' }).end(JSON.stringify(value));
  if (req.method !== 'POST') return json({});
  if (req.url.includes('count_tokens')) return json({ input_tokens: 10 });
  const request = JSON.parse(body || '{}');
  if (!request.messages) return json({});
  if (request.stream) return res.writeHead(200, { 'content-type': 'text/event-stream' }).end(events(request.model, answer(request)));
  json({ id: 'msg_mock', type: 'message', role: 'assistant', model: request.model, content: [{ type: 'text', text: 'ok' }], stop_reason: 'end_turn', stop_sequence: null, usage: { input_tokens: 10, output_tokens: 1 } });
}).listen(Number(port), '127.0.0.1');
