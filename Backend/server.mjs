import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { timingSafeEqual } from 'node:crypto';
import { once } from 'node:events';

const here = dirname(fileURLToPath(import.meta.url));
await loadDotEnv(resolve(here, '.env'));

const host = process.env.HOST || '127.0.0.1';
const port = parseInteger(process.env.PORT, 4317, 1, 65535);
const accessToken = process.env.NPC_ACCESS_TOKEN || '';
const allowedModels = new Set((process.env.ALLOWED_MODELS || 'deepseek-flash,deepseek-v4-pro')
  .split(',').map(value => value.trim()).filter(Boolean));
const corsOrigin = process.env.CORS_ORIGIN || 'http://localhost:3000';
const deepSeekBaseUrl = (process.env.DEEPSEEK_BASE_URL || 'https://api.deepseek.com').replace(/\/+$/, '');
const rateLimit = new Map();
const maximumRequestsPerMinute = 30;
const maximumConcurrentRequests = 4;
let activeRequests = 0;
const remoteHost = !['127.0.0.1', 'localhost', '::1'].includes(host);

if (remoteHost && !accessToken) {
  throw new Error('HOST exposes the proxy beyond this computer. Set NPC_ACCESS_TOKEN before starting.');
}

class HttpError extends Error {
  constructor(statusCode, message) {
    super(message);
    this.statusCode = statusCode;
  }
}

const server = createServer(async (request, response) => {
  addCorsHeaders(request, response);
  if (request.method === 'OPTIONS') {
    response.writeHead(204);
    response.end();
    return;
  }

  const pathname = new URL(request.url || '/', 'http://localhost').pathname;
  if (request.method === 'GET' && pathname === '/health') {
    sendJson(response, 200, {
      ready: Boolean(process.env.DEEPSEEK_API_KEY),
      speechToText: Boolean(process.env.STT_BASE_URL && process.env.STT_API_KEY),
      textToSpeech: Boolean(process.env.TTS_BASE_URL && process.env.TTS_API_KEY)
    });
    return;
  }

  if (!authorize(request)) {
    sendJson(response, 401, { error: { message: 'Proxy access was denied.' } });
    return;
  }
  if (!checkRateLimit(request, response))
    return;
  if (activeRequests >= maximumConcurrentRequests) {
    sendJson(response, 429, { error: { message: 'Too many active requests. Try again shortly.' } });
    return;
  }

  activeRequests++;
  try {
    if (request.method === 'POST' && pathname === '/v1/chat/completions') {
      await proxyChat(request, response);
    } else if (request.method === 'POST' && pathname === '/v1/audio/transcriptions') {
      await proxyTranscription(request, response);
    } else if (request.method === 'POST' && pathname === '/v1/audio/speech') {
      await proxySpeech(request, response);
    } else {
      sendJson(response, 404, { error: { message: 'Route not found.' } });
    }
  } catch (error) {
    if (!response.headersSent) {
      const status = error instanceof HttpError ? error.statusCode : 500;
      const message = error instanceof HttpError ? error.message : 'The local NPC service failed to complete the request.';
      sendJson(response, status, { error: { message } });
    } else if (!response.destroyed) {
      response.end();
    }
    if (!(error instanceof HttpError))
      console.error('[npc-proxy] request failed:', error?.message || 'unknown error');
  } finally {
    activeRequests--;
  }
});

server.listen(port, host, () => {
  console.log(`[npc-proxy] listening on http://${host}:${port}`);
  console.log(`[npc-proxy] DeepSeek ${process.env.DEEPSEEK_API_KEY ? 'configured' : 'not configured'}; ` +
    `STT ${process.env.STT_API_KEY && process.env.STT_BASE_URL ? 'configured' : 'disabled'}; ` +
    `TTS ${process.env.TTS_API_KEY && process.env.TTS_BASE_URL ? 'configured' : 'disabled'}`);
});

async function proxyChat(request, response) {
  if (!process.env.DEEPSEEK_API_KEY)
    throw new HttpError(503, 'Set DEEPSEEK_API_KEY in Backend/.env, then restart the service.');

  const input = await readJson(request, 2 * 1024 * 1024);
  validateChatRequest(input);
  const upstreamBody = {
    model: input.model,
    messages: input.messages,
    stream: true,
    max_tokens: parseInteger(input.max_tokens, 1024, 128, 8192),
    thinking: { type: 'disabled' },
    tool_choice: 'auto',
    tools: [buildNpcActionTool()]
  };

  const abortController = new AbortController();
  const timeout = setTimeout(() => abortController.abort(), 180_000);
  response.on('close', () => {
    if (!response.writableEnded)
      abortController.abort();
  });

  let upstream;
  try {
    upstream = await fetch(`${deepSeekBaseUrl}/chat/completions`, {
      method: 'POST',
      headers: {
        authorization: `Bearer ${process.env.DEEPSEEK_API_KEY}`,
        'content-type': 'application/json',
        accept: 'text/event-stream'
      },
      body: JSON.stringify(upstreamBody),
      signal: abortController.signal
    });
  } catch {
    clearTimeout(timeout);
    throw new HttpError(502, 'Could not reach the configured DeepSeek API. Check the network and provider settings.');
  }

  if (!upstream.ok) {
    clearTimeout(timeout);
    const retryAfter = upstream.headers.get('retry-after');
    if (retryAfter && /^\d{1,3}$/.test(retryAfter))
      response.setHeader('retry-after', retryAfter);
    const detail = redactSecrets((await upstream.text()).slice(0, 4096));
    sendJson(response, upstream.status, { error: { message: detail || `DeepSeek returned HTTP ${upstream.status}.` } });
    return;
  }

  response.writeHead(200, {
    'content-type': 'text/event-stream; charset=utf-8',
    'cache-control': 'no-cache, no-transform',
    connection: 'keep-alive',
    'x-content-type-options': 'nosniff'
  });

  try {
    const reader = upstream.body?.getReader();
    if (!reader)
      throw new Error('The DeepSeek response did not contain a stream.');
    while (true) {
      const { done, value } = await reader.read();
      if (done)
        break;
      if (!response.write(Buffer.from(value)))
        await once(response, 'drain');
    }
    response.end();
  } catch (error) {
    if (!response.destroyed) {
      const message = abortController.signal.aborted ? 'Request was cancelled or timed out.' : 'The upstream response stream was interrupted.';
      const payload = JSON.stringify({ error: { message } });
      response.write(`event: error\ndata: ${payload}\n\n`);
      response.end();
    }
  } finally {
    clearTimeout(timeout);
  }
}

async function proxyTranscription(request, response) {
  if (!process.env.STT_BASE_URL || !process.env.STT_API_KEY)
    throw new HttpError(503, 'Voice input is not configured. Set STT_BASE_URL and STT_API_KEY in Backend/.env.');

  const rawBody = await readBody(request, 20 * 1024 * 1024);
  let form;
  try {
    const localRequest = new Request('http://localhost/upload', {
      method: 'POST',
      headers: request.headers,
      body: rawBody
    });
    form = await localRequest.formData();
  } catch {
    throw new HttpError(400, 'The speech upload was not a valid multipart form.');
  }

  const file = form.get('file');
  if (!file || typeof file.arrayBuffer !== 'function')
    throw new HttpError(400, 'The speech upload did not include an audio file.');

  const forwarded = new FormData();
  const audioBlob = new Blob([await file.arrayBuffer()], { type: file.type || 'audio/wav' });
  forwarded.append('file', audioBlob, file.name || 'voice.wav');
  forwarded.append('model', process.env.STT_MODEL || String(form.get('model') || 'whisper-1'));

  const upstream = await fetch(normalizeProviderEndpoint(process.env.STT_BASE_URL, 'audio/transcriptions'), {
    method: 'POST',
    headers: { authorization: `Bearer ${process.env.STT_API_KEY}` },
    body: forwarded,
    signal: AbortSignal.timeout(180_000)
  });
  const text = await upstream.text();
  if (!upstream.ok) {
    sendJson(response, upstream.status, { error: { message: redactSecrets(text.slice(0, 4096)) || `Speech recognition returned HTTP ${upstream.status}.` } });
    return;
  }
  response.writeHead(200, { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store' });
  response.end(text);
}

async function proxySpeech(request, response) {
  if (!process.env.TTS_BASE_URL || !process.env.TTS_API_KEY)
    throw new HttpError(503, 'Voice playback is not configured. Set TTS_BASE_URL and TTS_API_KEY in Backend/.env.');

  const input = await readJson(request, 64 * 1024);
  if (typeof input.input !== 'string' || input.input.length < 1 || input.input.length > 8000)
    throw new HttpError(400, 'Speech text must contain between 1 and 8000 characters.');

  const upstream = await fetch(normalizeProviderEndpoint(process.env.TTS_BASE_URL, 'audio/speech'), {
    method: 'POST',
    headers: {
      authorization: `Bearer ${process.env.TTS_API_KEY}`,
      'content-type': 'application/json',
      accept: 'audio/mpeg'
    },
    body: JSON.stringify({
      model: process.env.TTS_MODEL || input.model || 'tts-1',
      input: input.input,
      voice: process.env.TTS_VOICE || input.voice || 'alloy',
      response_format: 'mp3'
    }),
    signal: AbortSignal.timeout(180_000)
  });

  if (!upstream.ok) {
    const detail = redactSecrets((await upstream.text()).slice(0, 4096));
    sendJson(response, upstream.status, { error: { message: detail || `Speech synthesis returned HTTP ${upstream.status}.` } });
    return;
  }

  response.writeHead(200, {
    'content-type': upstream.headers.get('content-type') || 'audio/mpeg',
    'cache-control': 'no-store',
    'x-content-type-options': 'nosniff'
  });
  const reader = upstream.body?.getReader();
  if (!reader)
    throw new HttpError(502, 'The speech service did not return audio.');
  while (true) {
    const { done, value } = await reader.read();
    if (done)
      break;
    if (!response.write(Buffer.from(value)))
      await once(response, 'drain');
  }
  response.end();
}

function validateChatRequest(input) {
  if (!input || typeof input !== 'object' || !Array.isArray(input.messages))
    throw new HttpError(400, 'A messages array is required.');
  if (!allowedModels.has(input.model))
    throw new HttpError(400, `Model is not allowed by this local service: ${String(input.model || '').slice(0, 80)}.`);
  if (input.messages.length < 1 || input.messages.length > 60)
    throw new HttpError(400, 'A conversation must contain between 1 and 60 messages.');

  for (const message of input.messages) {
    if (!message || !['system', 'user', 'assistant', 'tool'].includes(message.role))
      throw new HttpError(400, 'A conversation contains an unsupported message role.');
    if (message.content != null && (typeof message.content !== 'string' || message.content.length > 20_000))
      throw new HttpError(400, 'A conversation message is too large.');
    if (message.role === 'assistant' && message.tool_calls != null) {
      if (!Array.isArray(message.tool_calls) || message.tool_calls.length > 4)
        throw new HttpError(400, 'An assistant message contains too many tool calls.');
      for (const call of message.tool_calls) {
        if (call?.type !== 'function' || !call.id || call.function?.name !== 'npc_action' ||
            typeof call.function?.arguments !== 'string' || call.function.arguments.length > 2048)
          throw new HttpError(400, 'An assistant message contains an invalid action call.');
      }
    }
    if (message.role === 'tool' && (!message.tool_call_id || typeof message.content !== 'string'))
      throw new HttpError(400, 'A tool response is missing its call ID or result.');
  }
}

function buildNpcActionTool() {
  return {
    type: 'function',
    function: {
      name: 'npc_action',
      description: 'Play one safe cosmetic gesture and facial mood on the NPC in the Unity scene.',
      parameters: {
        type: 'object',
        additionalProperties: false,
        properties: {
          action: { type: 'string', enum: ['idle', 'wave', 'nod', 'point_left', 'point_right'] },
          mood: { type: 'string', enum: ['calm', 'happy', 'curious', 'concerned'] }
        },
        required: ['action', 'mood']
      }
    }
  };
}

async function readJson(request, maximumBytes) {
  const bytes = await readBody(request, maximumBytes);
  try {
    return JSON.parse(bytes.toString('utf8'));
  } catch {
    throw new HttpError(400, 'Request body must be valid JSON.');
  }
}

async function readBody(request, maximumBytes) {
  const chunks = [];
  let length = 0;
  for await (const chunk of request) {
    length += chunk.length;
    if (length > maximumBytes)
      throw new HttpError(413, 'Request body is too large.');
    chunks.push(chunk);
  }
  return Buffer.concat(chunks, length);
}

function normalizeProviderEndpoint(baseUrl, suffix) {
  const trimmed = baseUrl.replace(/\/+$/, '');
  const expected = `/${suffix}`;
  return trimmed.endsWith(expected) ? trimmed : `${trimmed}/${suffix}`;
}

function authorize(request) {
  if (!accessToken)
    return !remoteHost;
  const supplied = (request.headers.authorization || '').replace(/^Bearer\s+/i, '');
  const expectedBytes = Buffer.from(accessToken);
  const suppliedBytes = Buffer.from(supplied);
  return suppliedBytes.length === expectedBytes.length && timingSafeEqual(suppliedBytes, expectedBytes);
}

function checkRateLimit(request, response) {
  const now = Date.now();
  const address = request.socket.remoteAddress || 'unknown';
  let entry = rateLimit.get(address);
  if (!entry || now - entry.startedAt >= 60_000) {
    entry = { startedAt: now, count: 0 };
    rateLimit.set(address, entry);
  }
  entry.count++;
  if (entry.count <= maximumRequestsPerMinute)
    return true;

  response.setHeader('retry-after', '60');
  sendJson(response, 429, { error: { message: 'Too many requests from this client. Try again in a minute.' } });
  if (rateLimit.size > 1000) {
    for (const [key, value] of rateLimit)
      if (now - value.startedAt >= 60_000) rateLimit.delete(key);
  }
  return false;
}

function addCorsHeaders(request, response) {
  const origin = request.headers.origin;
  if (origin && (corsOrigin === '*' || origin === corsOrigin)) {
    response.setHeader('access-control-allow-origin', corsOrigin === '*' ? '*' : origin);
    response.setHeader('vary', 'Origin');
    response.setHeader('access-control-allow-methods', 'GET, POST, OPTIONS');
    response.setHeader('access-control-allow-headers', 'Authorization, Content-Type');
    response.setHeader('access-control-max-age', '600');
  }
}

function sendJson(response, status, payload) {
  if (response.headersSent || response.destroyed)
    return;
  const body = JSON.stringify(payload);
  response.writeHead(status, {
    'content-type': 'application/json; charset=utf-8',
    'content-length': Buffer.byteLength(body),
    'cache-control': 'no-store',
    'x-content-type-options': 'nosniff'
  });
  response.end(body);
}

function redactSecrets(value) {
  return String(value || '').replace(/\b(sk-[A-Za-z0-9_-]{12,})\b/g, '[redacted]').slice(0, 4096);
}

function parseInteger(value, fallback, minimum, maximum) {
  const number = Number.parseInt(String(value ?? ''), 10);
  return Number.isFinite(number) ? Math.min(maximum, Math.max(minimum, number)) : fallback;
}

async function loadDotEnv(path) {
  if (!existsSync(path))
    return;
  const contents = await readFile(path, 'utf8');
  for (const line of contents.split(/\r?\n/)) {
    const trimmed = line.trim();
    if (!trimmed || trimmed.startsWith('#'))
      continue;
    const separator = trimmed.indexOf('=');
    if (separator < 1)
      continue;
    const name = trimmed.slice(0, separator).trim();
    let value = trimmed.slice(separator + 1).trim();
    if ((value.startsWith('"') && value.endsWith('"')) || (value.startsWith("'") && value.endsWith("'")))
      value = value.slice(1, -1);
    if (!Object.hasOwn(process.env, name))
      process.env[name] = value;
  }
}
