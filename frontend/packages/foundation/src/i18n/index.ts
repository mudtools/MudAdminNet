import namespaces from './namespaces.json';

export type SupportedLanguagesType = 'en-US' | 'zh-CN';

/** 单个语言包的命名空间集合，如 `ui`、`http`、`common`。 */
export type LocaleMessages = Record<string, Record<string, unknown>>;

export interface LocaleBundle {
  default: LocaleMessages;
}

export interface LocaleMessagesOptions {
  /**
   * 只加载这些命名空间，按段前缀匹配：`ui` 命中 `ui.json`，`pages/app` 命中 `pages/app/**`。
   * 缺省加载全部。端侧应传 `core + 自身专属`，避免把其它端的页面词条打进产物。
   */
  namespaces?: readonly string[];
}

interface LocaleFile {
  load: () => Promise<unknown>;
  namespace: string;
}

/**
 * 语言包文件统一放在本包内，作为三端唯一文案来源：
 * 移动端（禁止依赖 `@mud/ui`）与 PC 端都从这里读取，避免各端复制文案造成漂移。
 */
const modules = import.meta.glob('./langs/**/*.json');

function buildLocaleFiles() {
  const files: Record<SupportedLanguagesType, LocaleFile[]> = {
    'en-US': [],
    'zh-CN': [],
  };
  for (const [path, load] of Object.entries(modules)) {
    const match = path.match(/\.\/langs\/([^/]+)\/(.+)\.json$/);
    const [, locale, namespace] = match ?? [];
    if (!locale || !namespace || !(locale in files)) continue;
    files[locale as SupportedLanguagesType].push({ load, namespace });
  }
  return files;
}

const localeFiles = buildLocaleFiles();

/** 命名空间按段前缀匹配：`pages/app` 命中 `pages/app` 与 `pages/app/profile`，不命中 `pages/apple`。 */
function isNamespaceIncluded(namespace: string, includes?: readonly string[]) {
  if (!includes) return true;
  return includes.some(
    (entry) => namespace === entry || namespace.startsWith(`${entry}/`),
  );
}

/**
 * 把 `pages/workflow/form` 这类带层级的命名空间写入消息树，使
 * `langs/zh-CN/pages/workflow.json` 与 `pages/workflow/form.json` 合并到同一个 `pages.workflow` 命名空间。
 * 无层级的命名空间（`ui`、`http`）行为不变。
 * @param {LocaleMessages} messages 目标消息树
 * @param {string} namespace 文件相对路径（不含扩展名）
 * @param {Record<string, unknown>} value 文件内容
 */
function assignNamespace(
  messages: LocaleMessages,
  namespace: string,
  value: Record<string, unknown>,
) {
  const segments = namespace.split(/[./]/).filter(Boolean);
  let current: Record<string, unknown> = messages;
  for (const segment of segments.slice(0, -1)) {
    const child = current[segment];
    current[segment] =
      child && typeof child === 'object' && !Array.isArray(child) ? child : {};
    current = current[segment] as Record<string, unknown>;
  }
  const leaf = segments.at(-1);
  if (!leaf) {
    return;
  }
  current[leaf] = {
    ...(current[leaf] as Record<string, unknown> | undefined),
    ...value,
  };
}

/**
 * 读取指定语言的完整语言包（按命名空间聚合，懒加载）。
 * 文件名即命名空间：`ui.json` -> 键 `ui.fallback.http.unauthorized`；
 * 子目录形成层级：`pages/system.json` -> 键 `pages.system.dept.name`。
 */
async function getLocaleMessages(
  lang: SupportedLanguagesType,
  options: LocaleMessagesOptions = {},
): Promise<LocaleBundle | undefined> {
  const files = localeFiles[lang];
  if (!files) return undefined;
  const { namespaces } = options;
  const messages: LocaleMessages = {};
  for (const { load, namespace } of files) {
    if (!isNamespaceIncluded(namespace, namespaces)) continue;
    const module = (await load()) as { default?: Record<string, unknown> };
    assignNamespace(messages, namespace, module.default ?? {});
  }
  return { default: messages };
}

/**
 * 按 `ui.fallback.http.unauthorized` 形式的扁平键在语言包中查找文案。
 *
 * 移动端没有 vue-i18n 运行时，需要同步查表；未命中时返回 undefined 由调用方兜底。
 */
function resolveLocaleMessage(
  messages: LocaleMessages | undefined,
  key: string,
): string | undefined {
  if (!messages) return undefined;
  let current: unknown = messages;
  for (const segment of key.split('.')) {
    if (!current || typeof current !== 'object') return undefined;
    current = (current as Record<string, unknown>)[segment];
  }
  return typeof current === 'string' ? current : undefined;
}

export { getLocaleMessages, resolveLocaleMessage };

/**
 * 三端公共词条命名空间：任何端都可引用，禁止放端专属文案。
 * 端专属词条只能落在 `pages/<端>/` 下，由 `scripts/check-i18n-namespaces.mjs` 双向校验。
 */
export const CORE_NAMESPACES: readonly string[] = namespaces.core;

/** 各端专属命名空间，只能被对应端引用。 */
export const END_NAMESPACES: Readonly<
  Record<'admin' | 'app' | 'home', readonly string[]>
> = namespaces;
