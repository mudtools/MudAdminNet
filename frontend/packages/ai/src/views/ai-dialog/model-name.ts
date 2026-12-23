/**
 * 气泡元信息里的模型展示名：按配置映射 displayName，找不到回退 modelKey 原文。
 */
export function createModelNameResolver(
  models: () => undefined | { displayName?: string; modelKey: string }[],
) {
  return (modelKey?: null | string): string => {
    const key = modelKey?.trim();
    if (!key) {
      return '';
    }
    return models()?.find((item) => item.modelKey === key)?.displayName ?? '';
  };
}
