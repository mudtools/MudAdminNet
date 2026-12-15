import { isValidQuartzCron } from '@mud/foundation/utils';

export { isValidQuartzCron };

export function isValidEventKey(value?: string) {
  return /^[A-Za-z0-9][A-Za-z0-9_.:-]{0,199}$/.test(value?.trim() ?? '');
}

/** 入参映射必须是 JSON 对象，且每个目标变量都映射到字符串模板；空值返回空串 */
export function normalizeInputMapping(value?: string): null | string {
  const text = value?.trim() ?? '';
  if (!text) {
    return '';
  }
  try {
    const parsed: unknown = JSON.parse(text);
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
      return null;
    }
    if (Object.values(parsed).some((item) => typeof item !== 'string')) {
      return null;
    }
    return JSON.stringify(parsed);
  } catch {
    return null;
  }
}
