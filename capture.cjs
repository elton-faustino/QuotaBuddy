// Receives only the documented Claude Code status-line JSON. No network requests.
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const crypto = require('node:crypto');
let installedDirectory;
try { installedDirectory = JSON.parse(fs.readFileSync(path.join(__dirname, 'location.json'), 'utf8')).dataDirectory; } catch {}
const directory = process.env.QUOTA_BUDDY_DATA_DIR || installedDirectory || path.join(process.env.LOCALAPPDATA || path.join(os.homedir(), 'AppData', 'Local'), 'QuotaBuddy');
const file = path.join(directory, 'usage.json');
let raw = '';
process.stdin.setEncoding('utf8');
process.stdin.on('data', chunk => { raw += chunk; if (raw.length > 1048576) process.exit(0); });
process.stdin.on('error', () => process.exit(0));
process.stdin.on('end', () => {
  let input;
  try { input = JSON.parse(raw); if (!input || typeof input !== 'object') return; } catch { return; }
  const clean = value => typeof value === 'string' ? value.replace(/[\x00-\x1f\x7f-\x9f]/g, '').slice(0, 60) : '';
  const valid = value => value && Number.isFinite(value.used_percentage) && value.used_percentage >= 0 && value.used_percentage <= 100 && Number.isSafeInteger(value.resets_at) && value.resets_at > 0 && value.resets_at <= 253402300799;
  const rate = input.rate_limits || {};
  const parts = [];
  for (const [key, name] of [['five_hour', '5h'], ['seven_day', '7d']]) {
    if (valid(rate[key])) parts.push(`${name}: ${Math.round(rate[key].used_percentage)}%`);
  }
  process.stdout.write(`[${clean(input.model?.display_name) || 'Claude'}]${parts.length ? ' | ' + parts.join(' · ') : ' | Buddy aguardando limites'}\n`);
  let lock, temp;
  const lockPath = path.join(directory, 'capture.lock');
  try {
    fs.mkdirSync(directory, { recursive: true });
    // Serialize concurrent Claude sessions; stale locks recover after interrupted commands.
    for (let attempt = 0; attempt < 12; attempt++) {
      try { lock = fs.openSync(lockPath, 'wx'); break; }
      catch (error) {
        if (error.code !== 'EEXIST') throw error;
        try { if (Date.now() - fs.statSync(lockPath).mtimeMs > 10000) fs.unlinkSync(lockPath); } catch {}
        Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 20);
      }
    }
    if (lock === undefined) return;
    let prior = {};
    try { prior = JSON.parse(fs.readFileSync(file, 'utf8')); if (prior.schema !== 1) prior = {}; } catch {}
    const now = new Date().toISOString();
    const state = { schema: 1, fiveHour: prior.fiveHour || null, sevenDay: prior.sevenDay || null, lastEventAt: now, version: clean(input.version), signatures: prior.signatures || {} };
    const session = crypto.createHash('sha256').update(String(input.session_id || 'unknown')).digest('hex').slice(0, 16);
    const signatureWindow = value => valid(value) ? [value.used_percentage, value.resets_at] : null;
    const signature = JSON.stringify([Number.isFinite(input.cost?.total_api_duration_ms) ? input.cost.total_api_duration_ms : null, Number.isFinite(input.context_window?.total_output_tokens) ? input.context_window.total_output_tokens : null, signatureWindow(rate.five_hour), signatureWindow(rate.seven_day)]);
    const freshEvent = state.signatures[session] !== signature;
    for (const [source, dest] of [['five_hour', 'fiveHour'], ['seven_day', 'sevenDay']]) {
      const incoming = rate[source];
      if (!valid(incoming)) continue;
      const old = state[dest];
      // A replayed status line must not make a cached reading appear newly received.
      if (freshEvent || !old) state[dest] = { usedPercentage: incoming.used_percentage, resetsAt: incoming.resets_at, observedAt: now };
    }
    delete state.signatures[session];
    state.signatures[session] = signature;
    state.signatures = Object.fromEntries(Object.entries(state.signatures).slice(-32));
    temp = `${file}.${process.pid}.tmp`;
    fs.writeFileSync(temp, JSON.stringify(state, null, 2), { mode: 0o600 });
    fs.renameSync(temp, file);
  } catch { /* Never interrupt Claude Code because the widget is unavailable. */ }
  finally {
    if (temp) { try { fs.unlinkSync(temp); } catch {} }
    if (lock !== undefined) { try { fs.closeSync(lock); fs.unlinkSync(lockPath); } catch {} }
  }
});
