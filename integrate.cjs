const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
let installedDirectory;
try { installedDirectory = JSON.parse(fs.readFileSync(path.join(__dirname, 'location.json'), 'utf8')).dataDirectory; } catch {}
const data = process.env.QUOTA_BUDDY_DATA_DIR || installedDirectory || path.join(process.env.LOCALAPPDATA, 'QuotaBuddy');
const configDir = process.env.CLAUDE_CONFIG_DIR || path.join(os.homedir(), '.claude');
const settingsFile = path.join(configDir, 'settings.json');
const receiptFile = path.join(data, 'integration.json');
const slash = s => s.replace(/\\/g, '/');
const command = `"${slash(process.execPath)}" "${slash(path.join(__dirname, 'capture.cjs'))}"`;
const read = () => fs.existsSync(settingsFile) ? fs.readFileSync(settingsFile, 'utf8') : '{}';
const original = read();
const settings = JSON.parse(original.replace(/^\uFEFF/, ''));
fs.mkdirSync(data, { recursive: true });
fs.mkdirSync(configDir, { recursive: true });
if (process.argv.includes('--remove')) {
  if (!fs.existsSync(receiptFile)) { console.log('Nenhuma integração instalada.'); process.exit(0); }
  const receipt = JSON.parse(fs.readFileSync(receiptFile, 'utf8'));
  if (settings.statusLine?.command !== receipt.command) { console.log('A status line foi alterada depois da instalação; configuração preservada.'); process.exit(0); }
  if (receipt.previous === undefined) delete settings.statusLine;
  else settings.statusLine = receipt.previous;
} else {
  if (settings.statusLine?.command === command) { console.log('Integração já configurada.'); process.exit(0); }
  let priorReceipt;
  try { priorReceipt = JSON.parse(fs.readFileSync(receiptFile, 'utf8')); } catch {}
  const relocated = settings.statusLine && priorReceipt?.command === settings.statusLine.command;
  if (settings.statusLine && !relocated) throw new Error('Já existe uma status line. Ela foi preservada; integre manualmente antes de continuar.');
  const backup = relocated ? priorReceipt.backup : path.join(data, `claude-settings.backup-${Date.now()}.json`);
  if (!relocated) fs.writeFileSync(backup, original, { mode: 0o600 });
  // Relocation must retain the original pre-install status line for disconnect.
  const previous = relocated ? priorReceipt.previous : settings.statusLine;
  fs.writeFileSync(receiptFile, JSON.stringify({ command, previous, backup }, null, 2), { mode: 0o600 });
  settings.statusLine = { type: 'command', command };
}
if (read() !== original) throw new Error('As configurações mudaram durante a instalação. Execute novamente.');
const temp = settingsFile + '.buddy-' + process.pid + '.tmp';
fs.writeFileSync(temp, JSON.stringify(settings, null, 2) + '\n', { mode: 0o600 });
fs.renameSync(temp, settingsFile);
console.log(process.argv.includes('--remove') ? 'Integração removida; demais configurações preservadas.' : 'Integração local configurada.');
