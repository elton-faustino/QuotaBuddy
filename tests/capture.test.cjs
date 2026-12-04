const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { spawnSync, spawn } = require('node:child_process');
const root = path.resolve(__dirname, '..');
const base = fs.mkdtempSync(path.join(require('node:os').tmpdir(), 'quotabuddy-tests-'));
fs.mkdirSync(base, { recursive: true });
function harness(name) {
  const data = path.join(base, name); const config = path.join(data, 'claude');
  const env = { ...process.env, QUOTA_BUDDY_DATA_DIR: data, CLAUDE_CONFIG_DIR: config };
  return { data, config, env, capture(input) { const result = spawnSync(process.execPath, [path.join(root, 'capture.cjs')], { input: typeof input === 'string' ? input : JSON.stringify(input), env, encoding: 'utf8' }); assert.equal(result.status, 0, result.stderr); return result.stdout; }, state() { return JSON.parse(fs.readFileSync(path.join(data, 'usage.json'), 'utf8')); } };
}
const future = Math.floor(Date.now() / 1000) + 3600;
const message = (pct = 34.5) => ({session_id:'test-only', version:'2.1.282', model:{display_name:'Sonnet'}, cost:{total_api_duration_ms:250}, rate_limits:{five_hour:{used_percentage:pct,resets_at:future},seven_day:{used_percentage:61,resets_at:future+86400}}});
test('relocation updates the managed path and keeps original disconnect behavior', () => {
 const h=harness('relocation'); fs.mkdirSync(h.config,{recursive:true}); const f=path.join(h.config,'settings.json'); const original={model:'preserve'}; fs.writeFileSync(f,JSON.stringify(original));
 const first=spawnSync(process.execPath,[path.join(root,'integrate.cjs')],{env:h.env}); assert.equal(first.status,0);
 const before=JSON.parse(fs.readFileSync(f)); const relocated=path.join(h.data,'new-app'); fs.mkdirSync(relocated); fs.copyFileSync(path.join(root,'integrate.cjs'),path.join(relocated,'integrate.cjs'));
 const second=spawnSync(process.execPath,[path.join(relocated,'integrate.cjs')],{env:h.env}); assert.equal(second.status,0);
 const after=JSON.parse(fs.readFileSync(f)); assert.notEqual(after.statusLine.command,before.statusLine.command); assert.match(after.statusLine.command,/new-app/); assert.equal(after.model,'preserve');
 const remove=spawnSync(process.execPath,[path.join(relocated,'integrate.cjs'),'--remove'],{env:h.env}); assert.equal(remove.status,0); assert.deepEqual(JSON.parse(fs.readFileSync(f)),original);
});
test('captures percentages, zero and reset times without storing transcripts or secrets', () => {
 const h = harness('basic'); const m = message(0); m.transcript_path='PRIVATE'; m.api_key='DO-NOT-STORE';
 assert.match(h.capture(m), /5h: 0%/); const s=h.state(); assert.equal(s.fiveHour.usedPercentage,0); assert.equal(s.sevenDay.resetsAt,future+86400); assert.ok(s.fiveHour.observedAt); assert.ok(!JSON.stringify(s).includes('PRIVATE')); assert.ok(!JSON.stringify(s).includes('DO-NOT-STORE'));
});
test('replayed status line cannot refresh observation timestamp', () => {
 const h=harness('replay'); const m=message(); h.capture(m); let s=h.state(); s.fiveHour.observedAt=s.sevenDay.observedAt='2020-01-01T00:00:00.000Z'; fs.writeFileSync(path.join(h.data,'usage.json'),JSON.stringify(s));
 h.capture(m); assert.equal(h.state().fiveHour.observedAt,'2020-01-01T00:00:00.000Z');
 m.cost.total_api_duration_ms=500; h.capture(m); assert.notEqual(h.state().fiveHour.observedAt,'2020-01-01T00:00:00.000Z');
});
test('missing and invalid windows keep previous readings; malformed input is harmless', () => {
 const h=harness('missing'); h.capture(message()); const first=h.state(); h.capture({rate_limits:{five_hour:{used_percentage:101,resets_at:future}}}); assert.deepEqual(h.state().fiveHour,first.fiveHour); assert.deepEqual(h.state().sevenDay,first.sevenDay); h.capture('{'); assert.deepEqual(h.state().fiveHour,first.fiveHour);
 const empty=harness('empty'); empty.capture({}); assert.equal(empty.state().fiveHour,null);
});
test('independent window updates do not erase the weekly reading', () => {
 const h=harness('independent'); h.capture(message()); const m=message(52); delete m.rate_limits.seven_day; h.capture(m); assert.equal(h.state().fiveHour.usedPercentage,52); assert.equal(h.state().sevenDay.usedPercentage,61);
});
test('overlapping sessions produce a valid atomic snapshot', async () => {
 const h=harness('parallel'); await Promise.all(Array.from({length:8},(_,i)=>new Promise((resolve,reject)=>{const child=spawn(process.execPath,[path.join(root,'capture.cjs')],{env:h.env,stdio:['pipe','ignore','pipe']}); child.on('error',reject); child.on('close',code=>code===0?resolve():reject(new Error('capture failed'))); child.stdin.end(JSON.stringify({...message(i),session_id:'session-'+i}));}))); const s=h.state(); assert.equal(s.schema,1); assert.equal(Object.keys(s.signatures).length,8); assert.ok(s.fiveHour.usedPercentage>=0&&s.fiveHour.usedPercentage<8);
});
test('install/remove preserve unrelated settings, protect existing status line', () => {
 const h=harness('integration'); fs.mkdirSync(h.config,{recursive:true}); const f=path.join(h.config,'settings.json'); const original={model:'keep',permissions:{allow:['example']},other:{deep:[1,2]}}; fs.writeFileSync(f,JSON.stringify(original));
 const run=(args=[])=>spawnSync(process.execPath,[path.join(root,'integrate.cjs'),...args],{env:h.env,encoding:'utf8'});
 assert.equal(run().status,0); let s=JSON.parse(fs.readFileSync(f)); assert.deepEqual(s.permissions,original.permissions); assert.match(s.statusLine.command,/capture.cjs/); assert.equal(run().status,0); assert.equal(run(['--remove']).status,0); assert.deepEqual(JSON.parse(fs.readFileSync(f)),original);
 fs.writeFileSync(f,JSON.stringify({...original,statusLine:{type:'command',command:'existing-tool'}})); assert.notEqual(run().status,0); assert.equal(JSON.parse(fs.readFileSync(f)).statusLine.command,'existing-tool');
});
test('physical sidecar location works without Codex environment variables', () => {
 const data=path.join(base,'physical-data'); const app=path.join(base,'physical-app'); fs.mkdirSync(app,{recursive:true}); fs.copyFileSync(path.join(root,'capture.cjs'),path.join(app,'capture.cjs')); fs.writeFileSync(path.join(app,'location.json'),JSON.stringify({dataDirectory:data})); const env={...process.env,LOCALAPPDATA:path.join(base,'different-local-appdata')}; delete env.QUOTA_BUDDY_DATA_DIR;
 const r=spawnSync(process.execPath,[path.join(app,'capture.cjs')],{env,input:JSON.stringify(message()),encoding:'utf8'}); assert.equal(r.status,0); assert.equal(JSON.parse(fs.readFileSync(path.join(data,'usage.json'))).fiveHour.usedPercentage,34.5); assert.ok(!fs.existsSync(path.join(env.LOCALAPPDATA,'QuotaBuddy','usage.json')));
});
