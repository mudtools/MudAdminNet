import type { App, Component, InjectionKey, Plugin } from 'vue';
import type { I18n } from 'vue-i18n';

import type { WorkflowFormRuntimeApi } from '../api.js';

import { defineComponent, h } from 'vue';

import { registerFormControls } from './form-controls/index.js';

/** 运行期表单组件由 FormRender 渲染在宿主树内，自定义控件通过注入读取表单 API。 */
export const workflowFormRuntimeKey: InjectionKey<null | WorkflowFormRuntimeApi> =
  Symbol('mud-workflow-form-runtime');

export interface FormCreateInstance {
  component: (name: string, component: Component) => void;
  factory: (isolated?: boolean) => FormCreateInstance;
  install?: (app: App) => void;
  useApp: (fn: (factory: FormCreateInstance, app: App) => void) => void;
}

/** 当前表单的上传任务按 DOM 根隔离 */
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
  const remove = () => {
    tasks.delete(task);
  };
  task.then(remove, remove);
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
const isolatedRuntimes = new WeakMap<
  WorkflowFormRuntimeApi,
  Promise<FormCreateInstance>
>();
let runtimeModules:
  Promise<{ antdv: Plugin; formCreate: FormCreateInstance }> | undefined;
let formCreateReady = false;
let layoutReady = false;
let controlsReady = false;

/**
 * 设计器专有布局/标题组件（fcRow/col/fcTitle）不在运行时包里，
 * 这里注册等价的最小实现；只渲染结构与文本，不接受任何脚本或 HTML。
 */
function registerLayoutComponents(formCreate: FormCreateInstance) {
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

const i18nApplied = new WeakSet<App>();

/** i18n 实例可由宿主安装过，但运行期组件未随宿主安装时需要单独注册。 */
function applyI18n(app: App, i18n: I18n) {
  if (i18nApplied.has(app)) {
    return;
  }
  i18nApplied.add(app);
  app.use(i18n as unknown as Plugin);
}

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
  ]).then(([formCreateModule, antdvModule]) => ({
    antdv: antdvModule.default,
    formCreate: formCreateModule.default as unknown as FormCreateInstance,
  }));
  return runtimeModules;
}

function prepareFormCreate(formCreate: FormCreateInstance, antdv: Plugin) {
  if (!formCreateReady) {
    formCreate.useApp((_, app) => applyAntdv(app, antdv));
    formCreateReady = true;
  }
  registerLayoutComponents(formCreate);
  if (!controlsReady) {
    controlsReady = true;
    registerFormControls(formCreate);
  }
}

/**
 * 加载 form-create 运行时：
 * - FormRender 把返回的组件渲染在宿主树内，以继承 ConfigProvider 主题与 i18n；
 * - 每个表单 API 使用独立 factory，避免并发表单共享模块级注入状态；
 * - 表单 API 由 FormRender 在组件树内 provide，不在宿主应用上全局覆盖。
 */
export async function loadFormRuntime(
  hostApp?: App,
  formApi?: WorkflowFormRuntimeApi,
  i18n?: I18n,
): Promise<FormCreateInstance> {
  const { antdv, formCreate } = await loadRuntimeModules();
  prepareFormCreate(formCreate, antdv);

  let runtime = formCreate;
  if (formApi) {
    let ready = isolatedRuntimes.get(formApi);
    if (!ready) {
      ready = Promise.resolve().then(() => {
        const isolated = formCreate.factory(true);
        isolated.useApp((_, app) => {
          applyAntdv(app, antdv);
          if (i18n) {
            applyI18n(app, i18n);
          }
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
  }
  return runtime;
}
