// 鉴权授权加固在线冒烟（SQLite + 本地 Redis）：对应 auth-hardening-plan §8 判据 1/2/3/5/6
const BASE = 'http://127.0.0.1:5000';
const CID = 'e5cd7e4891bf95d1d19206ce24a7b32e';
const results = [];
const check = (name, ok, detail = '') => {
  results.push({ name, ok, detail });
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? '  [' + detail + ']' : ''}`);
};
const headers = (token) => ({
  'Content-Type': 'application/json',
  clientid: CID,
  ...(token ? { Authorization: `Bearer ${token}` } : {})
});
async function call(method, path, token, body) {
  const res = await fetch(BASE + path, { method, headers: headers(token), body: body ? JSON.stringify(body) : undefined });
  let json = null;
  try { json = await res.json(); } catch { /* 非 JSON 响应 */ }
  return { http: res.status, json };
}
const login = async (username) => {
  const r = await call('POST', '/auth/login', null, { clientId: CID, grantType: 'password', username, password: 'admin123' });
  if (r.json?.code !== 200) throw new Error(`登录失败 ${username}: ${r.json?.msg}`);
  return r.json.data;
};
const userIds = (listJson) => (listJson?.data?.rows ?? listJson?.data ?? []).map((u) => String(u.userId));
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

// —— 判据 1：登录 → 带权限请求 → 数据范围生效 ——
const admin = await login('admin');
const smoke = await login('smoke');
check('判1 admin/smoke 登录成功', !!admin.access_token && !!smoke.access_token);

const adminInfo = await call('GET', '/system/user/getInfo', admin.access_token);
check('判1 admin getInfo 200', adminInfo.json?.code === 200, `code=${adminInfo.json?.code}`);

const listAsSmoke = await call('GET', '/system/user/list?pageNum=1&pageSize=50', smoke.access_token);
const smokeIds = userIds(listAsSmoke.json);
check('判1 smoke 用户列表 200 且数据范围=本部门及以下', listAsSmoke.json?.code === 200 && smokeIds.length === 1 && smokeIds[0] === '200',
  `code=${listAsSmoke.json?.code} userIds=${smokeIds}`);
const listAsAdmin = await call('GET', '/system/user/list?pageNum=1&pageSize=50', admin.access_token);
check('判1 admin 列表可见全部用户(≥3)', userIds(listAsAdmin.json).length >= 3, `userIds=${userIds(listAsAdmin.json)}`);

// —— SSE 连接（判据 2 联动）——
let sseText = '';
const sseAbort = new AbortController();
const sseReady = (async () => {
  const res = await fetch(`${BASE}/resource/message?Authorization=${encodeURIComponent('Bearer ' + smoke.access_token)}`,
    { headers: { clientid: CID }, signal: sseAbort.signal });
  const reader = res.body.getReader();
  const decoder = new TextDecoder();
  try {
    while (true) {
      const { done, value } = await reader.read();
      if (done) break;
      sseText += decoder.decode(value, { stream: true });
    }
  } catch { /* 连接关闭 */ }
})();
for (let i = 0; i < 50 && !sseText.includes(': connected'); i++) await sleep(100);
check('判2 SSE 连接建立(: connected)', sseText.includes(': connected'));

// —— 判据 2：停用用户 → 原令牌立即 401 + SSE 收 revoked ——
const disable = await call('PUT', '/system/user/changeStatus', admin.access_token, { userId: 200, status: '1' });
check('判2 admin 停用 smoke 成功', disable.json?.code === 200, `code=${disable.json?.code} msg=${disable.json?.msg}`);
const afterDisable = await call('GET', '/system/user/list?pageNum=1&pageSize=50', smoke.access_token);
check('判2 停用后原令牌立即 401', afterDisable.json?.code === 401, `code=${afterDisable.json?.code} msg=${afterDisable.json?.msg}`);
for (let i = 0; i < 30 && !sseText.includes('revoked'); i++) await sleep(100);
check('判2 SSE 收到 revoked 帧', sseText.includes('event: message') && sseText.includes('data: revoked'),
  JSON.stringify(sseText.slice(-120)));
sseAbort.abort();
await sseReady.catch(() => {});

// —— 判据 3：refresh 单次使用 + 轮换 ——
await call('PUT', '/system/user/changeStatus', admin.access_token, { userId: 200, status: '0' });
const smoke2 = await login('smoke');
const refresh1 = await call('POST', '/auth/refresh', null, { refresh_token: smoke2.refresh_token });
check('判3 refresh 兑换成功且轮换', refresh1.json?.code === 200
  && refresh1.json.data.access_token !== smoke2.access_token
  && refresh1.json.data.refresh_token !== smoke2.refresh_token, `code=${refresh1.json?.code}`);
const replay = await call('POST', '/auth/refresh', null, { refresh_token: smoke2.refresh_token });
check('判3 旧 refresh 重放被拒绝', replay.json?.code !== 200, `code=${replay.json?.code} msg=${replay.json?.msg}`);
const rotated = refresh1.json.data;
const listRotated = await call('GET', '/system/user/list?pageNum=1&pageSize=50', rotated.access_token);
check('判3 轮换后新 access 可用', listRotated.json?.code === 200, `code=${listRotated.json?.code}`);

// —— 判据 5：登出 → 会话与 refresh 均失效 ——
const logout = await call('POST', '/auth/logout', rotated.access_token);
check('判5 登出成功', logout.json?.code === 200, `code=${logout.json?.code}`);
const afterLogout = await call('GET', '/system/user/list?pageNum=1&pageSize=50', rotated.access_token);
check('判5 登出后 access 401', afterLogout.json?.code === 401, `code=${afterLogout.json?.code}`);
const refreshAfterLogout = await call('POST', '/auth/refresh', null, { refresh_token: rotated.refresh_token });
check('判5 登出后 refresh 不可用', refreshAfterLogout.json?.code !== 200, `code=${refreshAfterLogout.json?.code} msg=${refreshAfterLogout.json?.msg}`);

// —— 判据 6：部门写命令 → 子树缓存版本失效 ——
const smoke3 = await login('smoke');
const warm = await call('GET', '/system/user/list?pageNum=1&pageSize=50', smoke3.access_token);
const warmIds = userIds(warm.json);
check('判6 缓存预热：仅见本部门子树用户', warmIds.includes('200') && !warmIds.includes('201'), `userIds=${warmIds}`);
const deptList = await call('GET', '/system/dept/list', admin.access_token);
let newDept = (deptList.json?.data ?? []).find((d) => d.deptName === '研发二组');
if (!newDept) {
  const addDept = await call('POST', '/system/dept', admin.access_token, { parentId: 101, deptName: '研发二组', orderNum: 1 });
  check('判6 新增子部门成功', addDept.json?.code === 200, `code=${addDept.json?.code} msg=${addDept.json?.msg}`);
  const refreshed = await call('GET', '/system/dept/list', admin.access_token);
  newDept = (refreshed.json?.data ?? []).find((d) => d.deptName === '研发二组');
}
check('判6 查到新部门ID', !!newDept, `deptId=${newDept?.deptId}`);
const existingUser = await call('GET', '/system/user/list?pageNum=1&pageSize=50&userName=smoke3', admin.access_token);
let smoke3User = userIds(existingUser.json).length ? (existingUser.json.data.rows ?? [])[0] : null;
if (!smoke3User) {
  const addUser = await call('POST', '/system/user', admin.access_token,
    { userName: 'smoke3', nickName: '冒烟用户三', password: 'admin123', deptId: newDept.deptId, status: '0' });
  check('判6 新部门下新增用户成功', addUser.json?.code === 200, `code=${addUser.json?.code} msg=${addUser.json?.msg}`);
  const again = await call('GET', '/system/user/list?pageNum=1&pageSize=50&userName=smoke3', admin.access_token);
  smoke3User = (again.json?.data?.rows ?? [])[0];
}
const afterDept = await call('GET', '/system/user/list?pageNum=1&pageSize=50', smoke3.access_token);
const afterIds = userIds(afterDept.json);
check('判6 同一会话立即看到新子树用户(缓存已失效)', afterIds.includes('200') && afterIds.includes(String(smoke3User.userId)) && !afterIds.includes('201'),
  `userIds=${afterIds}`);

const failed = results.filter((r) => !r.ok);
console.log(`\n结果：${results.length - failed.length}/${results.length} 通过`);
process.exit(failed.length ? 1 : 0);