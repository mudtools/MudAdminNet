export type SupportedLanguagesType = 'en-US' | 'zh-CN';

/** 单个语言包的命名空间集合，如 `ui`、`http`、`common`。 */
export type LocaleMessages = Record<string, Record<string, unknown>>;

export interface LocaleBundle {
  default: LocaleMessages;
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

/**
 * 把 `pages/system` 这类带层级的命名空间写入消息树，使
 * `langs/zh-CN/pages/system.json` 与 `pages.json` 合并到同一个 `pages` 命名空间。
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
): Promise<LocaleBundle | undefined> {
  const files = localeFiles[lang];
  if (!files) return undefined;
  const messages: LocaleMessages = {};
  for (const { load, namespace } of files) {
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
