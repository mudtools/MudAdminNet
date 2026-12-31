/** 受控控件属性归一化：上传 / 远程选择 / 单据编号只保留契约内键，脚本与远程地址一律不入库。 */

const source = (props: unknown): Record<string, unknown> =>
  props && typeof props === 'object' && !Array.isArray(props)
    ? (props as Record<string, unknown>)
    : {};

/** 附件上传属性白名单（与运行期 UploadField 及后端校验一致）。 */
export const UPLOAD_PROP_KEYS: ReadonlySet<string> = new Set([
  'accept',
  'disabled',
  'maxCount',
  'multiple',
  'placeholder',
]);

export function normalizeUploadProps(props: unknown): Record<string, unknown> {
  const raw = source(props);
  const maxCount = Number(raw.maxCount);
  const next: Record<string, unknown> = {
    multiple: raw.multiple !== false,
    maxCount: Number.isInteger(maxCount)
      ? Math.min(Math.max(maxCount, 1), 20)
      : 5,
    accept: typeof raw.accept === 'string' ? raw.accept.slice(0, 200) : '',
    disabled: raw.disabled === true,
  };
  if (typeof raw.placeholder === 'string' && raw.placeholder.trim()) {
    next.placeholder = raw.placeholder.slice(0, 100);
  }
  return next;
}

/** 远程选择属性白名单（与运行期 RemoteSelect 及后端校验一致）。 */
export const REMOTE_SELECT_PROP_KEYS: ReadonlySet<string> = new Set([
  'clearable',
  'disabled',
  'placeholder',
  'sourceKey',
]);

export function normalizeRemoteSelectProps(
  props: unknown,
): Record<string, unknown> {
  const raw = source(props);
  const next: Record<string, unknown> = {
    sourceKey: typeof raw.sourceKey === 'string' ? raw.sourceKey.trim() : '',
    clearable: raw.clearable !== false,
    disabled: raw.disabled === true,
  };
  if (typeof raw.placeholder === 'string' && raw.placeholder.trim()) {
    next.placeholder = raw.placeholder.slice(0, 100);
  }
  return next;
}

/** 单据编号属性归一化：只保留 ruleCode/placeholder/disabled，规则编码草稿可空。 */
export function normalizeBillCodeProps(
  props: unknown,
): Record<string, unknown> {
  const raw = source(props);
  const next: Record<string, unknown> = {
    ruleCode: typeof raw.ruleCode === 'string' ? raw.ruleCode.trim() : '',
    disabled: raw.disabled === true,
  };
  if (typeof raw.placeholder === 'string' && raw.placeholder.trim()) {
    next.placeholder = raw.placeholder.trim().slice(0, 100);
  }
  return next;
}
