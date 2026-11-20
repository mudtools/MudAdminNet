// 鉴权授权加固在线冒烟 判据4：access 过期后 refresh 重建新鲜快照（需 Jwt__AccessTokenExpiresSeconds=5 启动 Api）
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
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

// 1) smoke 登录，基线权限快照
const smoke = await login('smoke');
const baseline = await call('GET', '/system/user/getInfo', smoke.access_token);
const basePerms = baseline.json?.data?.permissions ?? [];
check('判4 基线 getInfo 权限=system:user:list', baseline.json?.code === 200
  && basePerms.includes('system:user:list') && !basePerms.includes('smoke:fresh:check'),
  `permissions=${basePerms}`);

// 2) 等待 access 会话过期（TTL=5s）
await sleep(7000);
const expired = await call('GET', '/system/user/list?pageNum=1&pageSize=10', smoke.access_token);
check('判4 access 过期后原令牌 401', expired.json?.code === 401, `code=${expired.json?.code} msg=${expired.json?.msg}`);

// 3) 会话过期后再做权限变更（此时 RefreshByRoleAsync 无在线会话可刷，重建必须读 DB 才能拿到新权限）
const admin = await login('admin');
const addMenu = await call('POST', '/system/menu', admin.access_token,
  { menuName: '冒烟新鲜度', parentId: 1000, orderNum: 99, menuType: 'F', perms: 'smoke:fresh:check', status: '0' });
check('判4 新增按钮菜单成功', addMenu.json?.code === 200, `code=${addMenu.json?.code} msg=${addMenu.json?.msg}`);
const menuList = await call('GET', '/system/menu/list', admin.access_token);
const freshMenu = (menuList.json?.data ?? []).find((m) => m.perms === 'smoke:fresh:check');
check('判4 查到新菜单ID', !!freshMenu, `menuId=${freshMenu?.menuId}`);
const grant = await call('PUT', '/system/role/permission', admin.access_token,
  { roleId: 2, dataScope: '4', menuCheckStrictly: true, deptCheckStrictly: true, menuIds: [1000, freshMenu.menuId] });
check('判4 角色2授权新菜单成功', grant.json?.code === 200, `code=${grant.json?.code} msg=${grant.json?.msg}`);

// 4) refresh：会话已过期 → 走 RebuildAsync 重建新鲜快照
const refreshed = await call('POST', '/auth/refresh', null, { refresh_token: smoke.refresh_token });
check('判4 过期后 refresh 成功且轮换', refreshed.json?.code === 200
  && refreshed.json.data.access_token !== smoke.access_token
  && refreshed.json.data.refresh_token !== smoke.refresh_token,
  `code=${refreshed.json?.code} msg=${refreshed.json?.msg}`);
const rebuilt = refreshed.json?.data ?? {};
check('判4 重建快照含新权限(scope)', (rebuilt.scope ?? '').split(',').includes('smoke:fresh:check'), `scope=${rebuilt.scope}`);

// 5) 新 access 的 getInfo 权限快照必须新鲜
const after = await call('GET', '/system/user/getInfo', rebuilt.access_token);
const afterPerms = after.json?.data?.permissions ?? [];
check('判4 新会话 getInfo 含新旧权限', after.json?.code === 200
  && afterPerms.includes('system:user:list') && afterPerms.includes('smoke:fresh:check'),
  `permissions=${afterPerms}`);
const list = await call('GET', '/system/user/list?pageNum=1&pageSize=10', rebuilt.access_token);
check('判4 新 access 业务请求可用', list.json?.code === 200, `code=${list.json?.code}`);
const replay = await call('POST', '/auth/refresh', null, { refresh_token: smoke.refresh_token });
check('判4 旧 refresh 重放被拒绝', replay.json?.code !== 200, `code=${replay.json?.code} msg=${replay.json?.msg}`);

const failed = results.filter((r) => !r.ok);
console.log(`\n结果：${results.length - failed.length}/${results.length} 通过`);
process.exit(failed.length ? 1 : 0);