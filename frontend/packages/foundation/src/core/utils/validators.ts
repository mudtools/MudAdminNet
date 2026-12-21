/**
 * 通用格式校验（纯函数，无环境依赖）。
 *
 * 手机号 / 邮箱此前在管理端两个表单各写一份正则，部门表单那份还混入了逗号字符类，
 * 导致 6/9 号段被误判。这里作为唯一来源，新增消费方直接引用，不要再复制字面量。
 */

/** 中国大陆手机号：1 开头，第二位 3-9，共 11 位 */
export const CHINESE_MOBILE_PATTERN = /^1[3-9]\d{9}$/;

/** 邮箱：本地部分 + @ + 域名 + 至少两个字母的顶级域 */
export const EMAIL_PATTERN = /^[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}$/;

/**
 * 是否为中国大陆手机号。
 * 空值交由必填规则处理，这里只做格式判断。
 */
export function isChineseMobile(value?: null | string): boolean {
  const text = value?.trim() ?? '';
  return text !== '' && CHINESE_MOBILE_PATTERN.test(text);
}

/** 是否为合法邮箱（空值返回 false，是否必填由调用方决定）。 */
export function isEmail(value?: null | string): boolean {
  const text = value?.trim() ?? '';
  return text !== '' && EMAIL_PATTERN.test(text);
}
