import type { App, InjectionKey, Plugin } from 'vue';

import type { WorkflowFormRuntimeApi } from '../api.js';

import { defineComponent, h } from 'vue';

import { registerFormControls } from './form-controls';

type UseApp = (fn: (factory: any, app: App) => void) => void;

/** form-create 会创建独立 Vue 应用，自定义控件从该应用注入表单 API。 */
export const workflowFormRuntimeKey: InjectionKey<null | WorkflowFormRuntimeApi> =
  Symbol('mud-workflow-form-runtime');

/** 当前表单的上传任务按 DOM 根隔离，兼容 form-create 创建独立 Vue 应用 */
const formUploadTasks = new WeakMap<HTMLElement, Set<Promise<void>>>();

export function registerFormUploadTask(
  root: HTMLElement | null,
  task: Promise<void>,
) {
  if (!root) {
    return;
  }
  const tasks = formUploadTasks.get(root) ?? new Set<Promise<void>>();
  formUploadTasks.set(root, tasks);
  tasks.add(task);
  void task.finally(() => tasks.delete(task));
}

export async function waitForFormUploadTasks(root: HTMLElement | null) {
  const tasks = root ? formUploadTasks.get(root) : undefined;
  if (!tasks || tasks.size === 0) {
    return;
  }
  // 上传过程中可能继续追加文件，循环直到当前表单没有未完成任务
  do {
    await Promise.all([...tasks]);
  } while (tasks.size > 0);
}

const antdvApplied = new WeakSet<App>();
const isolatedRuntimes = new WeakMap<WorkflowFormRuntimeApi, Promise<any>>();
let runtimeModules: Promise<{ antdv: Plugin; formCreate: any }> | undefined;
let formCreateReady = false;
let layoutReady = false;
let controlsReady = false;

/**
 * 设计器专有布局/标题组件（fcRow/col/fcTitle）不在运行时包里，
 * 这里注册等价的最小实现；只渲染结构与文本，不接受任何脚本或 HTML。
 */
function registerLayoutComponents(formCreate: any) {
  if (layoutReady) {
    return;
  }
  layoutReady = true;
  const width = (span?: number) =>
    typeof span === 'number' && span > 0 ? `${(span / 24) * 100}%` : '100%';

  formCreate.component(
    'FcRow',
    defineComponent({
      name: 'FcRow',
      props: {
        gutter: { type: [Number, String], default: 0 },
        justify: { type: String, default: undefined },
        align: { type: String, default: undefined },
      },
      setup(props, { slots }) {
        return () =>
          h(
            'div',
            {
              style: {
                display: 'flex',
                flexWrap: 'wrap',
                gap: `${Number(props.gutter) || 0}px`,
                justifyContent: props.justify,
                alignItems: props.align,
              },
            },
            slots.default?.(),
          );
      },
    }),
  );

  // 名称由 form-create 规则契约固定（fcRow/col/fcTitle），不能用 PascalCase 变量替代
  formCreate.component(
    // eslint-disable-next-line vue/multi-word-component-names, vue/no-reserved-component-names
    'Col',
    defineComponent({
      name: 'FcCol',
      props: {
        span: { type: Number, default: 24 },
        offset: { type: Number, default: 0 },
        push: { type: Number, default: 0 },
        pull: { type: Number, default: 0 },
      },
      setup(props, { slots }) {
        return () =>
          h(
            'div',
            {
              style: {
                width: width(props.span),
                marginLeft: props.offset ? width(props.offset) : undefined,
                position: props.push || props.pull ? 'relative' : undefined,
                left: props.push ? width(props.push) : undefined,
                right: props.pull ? width(props.pull) : undefined,
              },
            },
            slots.default?.(),
          );
      },
    }),
  );

  formCreate.component(
    'FcTitle',
    defineComponent({
      name: 'FcTitle',
      props: {
        title: { type: String, default: '' },
        size: { type: String, default: 'medium' },
        align: { type: String, default: undefined },
      },
      setup(props) {
        const sizes: Record<string, string> = {
          small: '14px',
          medium: '16px',
          large: '20px',
        };
        return () =>
          h(
            'div',
            {
              style: {
                fontSize: sizes[props.size] ?? props.size,
                fontWeight: 600,
                textAlign: props.align,
                margin: '8px 0',
              },
            },
            props.title,
          );
      },
    }),
  );
}

/** antdv-next 对同一应用重复 use 会触发 Vue 告警，这里按应用幂等注册 */
function applyAntdv(app: App, antdv: Plugin) {
  if (antdvApplied.has(app)) {
    return;
  }
  antdvApplied.add(app);
  app.use(antdv);
}

function loadRuntimeModules() {
  runtimeModules ??= Promise.all([
    import('@form-create/antdv-next'),
    import('antdv-next'),
  ]).then(([{ default: formCreate }, antdv]) => ({
    antdv: antdv.default,
    formCreate,
  }));
  return runtimeModules;
}

function prepareFormCreate(formCreate: any, antdv: Plugin) {
  if (!formCreateReady) {
    // 运行时 useApp(fn) 只接收一个回调，但包内 typings 误标为 useApp(factory, app)
    (formCreate.useApp as unknown as UseApp)((_, app) =>
      applyAntdv(app, antdv),
    );
    formCreateReady = true;
  }
  registerLayoutComponents(formCreate);
  if (!controlsReady) {
    controlsReady = true;
    registerFormControls(formCreate);
  }
}

/**
 * 加载 form-create 运行时，并保证 antdv 组件可被解析：
 * - formCreate.create() 会新建独立的 Vue 应用，必须在其中注册 antdv，否则 aInput 等解析失败；
 * - 每个表单 API 使用独立 factory，避免并发表单共享模块级注入状态；
 * - 表单设计器画布在宿主应用内渲染，需要显式传入宿主应用。
 */
export async function loadFormRuntime(
  hostApp?: App,
  formApi?: WorkflowFormRuntimeApi,
): Promise<any> {
  const { antdv, formCreate } = await loadRuntimeModules();
  prepareFormCreate(formCreate, antdv);

  let runtime = formCreate;
  if (formApi) {
    let ready = isolatedRuntimes.get(formApi);
    if (!ready) {
      ready = Promise.resolve().then(() => {
        const isolated = formCreate.factory(true);
        (isolated.useApp as unknown as UseApp)((_, app) => {
          applyAntdv(app, antdv);
          app.provide(workflowFormRuntimeKey, formApi);
        });
        return isolated;
      });
      isolatedRuntimes.set(formApi, ready);
    }
    runtime = await ready;
  }

  if (hostApp) {
    applyAntdv(hostApp, antdv);
    if (formApi) {
      hostApp.provide(workflowFormRuntimeKey, formApi);
    }
  }
  return runtime;
}
