// Mnemosyne - AI connections (main process).
// The app window builds each AI request; this file sends it to Claude or to a
// local model server and hands back the reply. Keeping it here means the
// Claude API key never enters the app window.
const Anthropic = require('@anthropic-ai/sdk');
const settings = require('./settings');

const active = new Map(); // requestId -> AbortController

// Lets the person cancel a request that's in progress.
function cancel(requestId) {
  const c = active.get(requestId);
  if (c) c.abort();
  active.delete(requestId);
}

function describeClaudeError(err) {
  if (err instanceof Anthropic.APIUserAbortError) return { kind: 'cancelled', message: 'Stopped.' };
  if (err instanceof Anthropic.AuthenticationError)
    return { kind: 'auth', message: 'Claude rejected the API key. Check it in AI Settings.' };
  if (err instanceof Anthropic.PermissionDeniedError)
    return { kind: 'auth', message: 'This API key is not allowed to use that model.' };
  if (err instanceof Anthropic.NotFoundError)
    return { kind: 'model', message: 'That Claude model was not found. Pick another in AI Settings.' };
  if (err instanceof Anthropic.RateLimitError)
    return { kind: 'rate', message: 'Claude is rate limiting this key. Wait a moment and try again.' };
  if (err instanceof Anthropic.BadRequestError) return { kind: 'request', message: `Claude couldn't read the request: ${err.message}` };
  if (err instanceof Anthropic.ContentTooLargeError)
    return { kind: 'size', message: 'This chat has grown too big to send to Claude. Start a new chat (AI > New AI Chat, or the ↻ button in the AI Assistant panel) and ask again.' };
  if (err instanceof Anthropic.APIConnectionError)
    return { kind: 'network', message: "Couldn't reach Claude. Check your internet connection." };
  if (err instanceof Anthropic.APIError) return { kind: 'api', message: `Claude error ${err.status}: ${err.message}` };
  return { kind: 'unknown', message: String(err && err.message ? err.message : err) };
}

// One Claude Messages API call. `params` comes from the window (model, system,
// tools, messages); the key and safety settings are added here.
async function claudeMessage(requestId, params) {
  const apiKey = settings.getApiKey();
  if (!apiKey) return { ok: false, error: { kind: 'auth', message: 'Add your Claude API key in AI Settings first.' } };

  const client = new Anthropic({ apiKey });
  const controller = new AbortController();
  active.set(requestId, controller);
  try {
    const message = await client.beta.messages.create(
      {
        model: params.model,
        max_tokens: 16000,
        system: params.system,
        tools: params.tools,
        messages: params.messages,
        output_config: { effort: params.effort || 'medium' },
        // The chat is sent again with every request. Caching lets Claude reuse
        // the part it has already read (cheaper and faster).
        cache_control: { type: 'ephemeral' },
        // If a safety check declines the request, let Claude retry it on a
        // suitable fallback model automatically.
        betas: ['server-side-fallback-2026-07-01'],
        fallbacks: 'default',
      },
      { signal: controller.signal }
    );
    return { ok: true, message };
  } catch (err) {
    return { ok: false, error: describeClaudeError(err) };
  } finally {
    active.delete(requestId);
  }
}

// Local model servers (Ollama, LM Studio and others) speak the same
// "chat completions" format, so one function covers them all.
function checkLocalUrl(baseUrl) {
  let u;
  try {
    u = new URL(baseUrl);
  } catch {
    throw new Error('The local server address is not a valid web address.');
  }
  if (u.protocol !== 'http:' && u.protocol !== 'https:') throw new Error('The local server address must start with http:// or https://');
  return u.href.replace(/\/+$/, '');
}

async function localChat(requestId, baseUrl, body) {
  const controller = new AbortController();
  active.set(requestId, controller);
  try {
    const url = checkLocalUrl(baseUrl) + '/chat/completions';
    const res = await fetch(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ ...body, stream: false }),
      signal: controller.signal,
    });
    const text = await res.text();
    if (!res.ok) return { ok: false, error: { kind: 'api', message: `Local server error ${res.status}: ${text.slice(0, 300)}` } };
    return { ok: true, message: JSON.parse(text) };
  } catch (err) {
    if (err.name === 'AbortError') return { ok: false, error: { kind: 'cancelled', message: 'Stopped.' } };
    return {
      ok: false,
      error: { kind: 'network', message: `Couldn't reach the local AI server. Is Ollama or LM Studio running? (${err.message})` },
    };
  } finally {
    active.delete(requestId);
  }
}

// Asks a local server which models it has, for the settings dropdown.
async function localModels(baseUrl) {
  try {
    const res = await fetch(checkLocalUrl(baseUrl) + '/models', { signal: AbortSignal.timeout(5000) });
    if (!res.ok) return { ok: false, error: { message: `Server answered ${res.status}` } };
    const data = await res.json();
    return { ok: true, models: (data.data || []).map((m) => m.id).filter(Boolean) };
  } catch (err) {
    return { ok: false, error: { message: `Couldn't reach the local AI server (${err.message}).` } };
  }
}

module.exports = { claudeMessage, localChat, localModels, cancel };
