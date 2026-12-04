// Mnemosyne - AI image generation (main process).
// Talks to a Stable Diffusion server running on this computer (or the local
// network) through the widely used AUTOMATIC1111 web API, which Forge,
// AUTOMATIC1111 and SD.Next all offer when started with --api.
const controllers = new Map();

function baseUrl(url) {
  const u = new URL(String(url || '').trim() || 'http://127.0.0.1:7860');
  if (u.protocol !== 'http:' && u.protocol !== 'https:') throw new Error('The server address must start with http:// or https://');
  return u.origin + u.pathname.replace(/\/+$/, '');
}

function friendly(err, url) {
  if (err.name === 'AbortError') return 'Stopped.';
  if (err.name === 'TimeoutError') return `The image generator at ${url} didn't answer in time. Check that it has finished starting and was started with the --api option.`;
  const code = err.cause && err.cause.code;
  if (code === 'ECONNREFUSED' || code === 'ENOTFOUND' || /fetch failed/.test(err.message))
    return `No image generator answered at ${url}. Start Forge or AUTOMATIC1111 with the --api option, or fix the address in AI Settings.`;
  return err.message || String(err);
}

async function test(url) {
  let base;
  try {
    base = baseUrl(url);
    const res = await fetch(`${base}/sdapi/v1/sd-models`, { signal: AbortSignal.timeout(8000) });
    if (!res.ok) return { ok: false, error: `The server answered with an error (${res.status}). Is the --api option on?` };
    const models = await res.json();
    return { ok: true, models: Array.isArray(models) ? models.map((m) => m.model_name || m.title).filter(Boolean) : [] };
  } catch (err) {
    return { ok: false, error: friendly(err, base || url) };
  }
}

async function generate(requestId, url, p) {
  let base;
  const controller = new AbortController();
  controllers.set(requestId, controller);
  try {
    base = baseUrl(url);
    const body = {
      prompt: String(p.prompt || ''),
      negative_prompt: String(p.negative_prompt || ''),
      width: p.width,
      height: p.height,
      steps: p.steps || 25,
      cfg_scale: p.guidance || 7,
      seed: Number.isInteger(p.seed) ? p.seed : -1,
      batch_size: 1,
      n_iter: 1,
    };
    const res = await fetch(`${base}/sdapi/v1/txt2img`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body),
      // Stop cancels it, and a stuck server can't keep the app waiting forever.
      signal: AbortSignal.any([controller.signal, AbortSignal.timeout(10 * 60 * 1000)]),
    });
    if (!res.ok) return { ok: false, error: `The image generator answered with an error (${res.status}).` };
    const data = await res.json();
    const image = data && Array.isArray(data.images) && data.images[0];
    if (!image) return { ok: false, error: 'The image generator sent back no picture.' };
    const b64 = String(image).replace(/^data:image\/\w+;base64,/, '');
    return { ok: true, dataUrl: `data:image/png;base64,${b64}` };
  } catch (err) {
    if (err.name === 'TimeoutError') return { ok: false, error: 'The image generator took too long (over 10 minutes).' };
    return { ok: false, error: friendly(err, base || url) };
  } finally {
    controllers.delete(requestId);
  }
}

function cancel(requestId) {
  const c = controllers.get(requestId);
  if (c) c.abort();
}

module.exports = { test, generate, cancel };
