import type { App, Plugin } from 'vue';

type UseApp = (fn: (factory: any, app: App) => void) => void;

const antdvApplied = new WeakSet<App>();
let formCreateReady = false;

/** antdv-next 对同一应用重复 use 会触发 Vue 告警，这里按应用幂等注册 */
function applyAntdv(app: App, antdv: Plugin) {
  if (antdvApplied.has(app)) {
    return;
  }
  antdvApplied.add(app);
  app.use(antdv);
}

/**
 * 加载 form-create 运行时，并保证 antdv 组件可被解析：
 * - formCreate.create() 会新建独立的 Vue 应用，必须在其中注册 antdv，否则 aInput 等解析失败；
 * - 表单设计器画布在宿主应用内渲染，需要显式传入宿主应用。
 */
export async function loadFormRuntime(hostApp?: App) {
  const [{ default: formCreate }, antdv] = await Promise.all([
    import('@form-create/antdv-next'),
    import('antdv-next'),
  ]);
  if (!formCreateReady) {
    // 运行时 useApp(fn) 只接收一个回调，但包内 typings 误标为 useApp(factory, app)
    (formCreate.useApp as unknown as UseApp)((_, app) =>
      applyAntdv(app, antdv.default),
    );
    formCreateReady = true;
  }
  if (hostApp) {
    applyAntdv(hostApp, antdv.default);
  }
  return formCreate;
}
