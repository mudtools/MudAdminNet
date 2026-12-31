/**
 * 属性面板格式逻辑（与上游 warm-flow 设计器行为逐条对齐，契约红线见迁移方案）。
 * 纯函数层：面板组件只负责渲染，拼接/解析/校验全部收口于此并由单测锁定。
 */

/** 跳转条件拆解结果 */
export interface SkipConditionParts {
  /** 条件名（比较类操作符才有） */
  condition: string;
  /** 操作符/表达式类型（gt/ge/eq/ne/lt/le/like/notLike/default/spel/snel） */
  conditionType: string;
  /** 条件值或表达式 */
  conditionValue: string;
}

const EXPRESSION_TYPES = ['default', 'spel', 'snel'];

/** 是否表达式类条件（default/spel/snel） */
function isExpressionConditionType(type?: string): boolean {
  return EXPRESSION_TYPES.includes(type ?? '');
}

/** 解析 skipCondition：`spel@@expr` / `default@@expr` / `snel@@expr` / `gt@name|value` 系 */
export function parseSkipCondition(skipCondition?: string): SkipConditionParts {
  const empty: SkipConditionParts = {
    condition: '',
    conditionType: '',
    conditionValue: '',
  };
  if (!skipCondition) return empty;
  const spl = skipCondition.split('@@');
  if (/^(spel|default|snel)/.test(skipCondition)) {
    return {
      condition: '',
      conditionType: spl[0] ?? '',
      conditionValue: spl[1] ?? '',
    };
  }
  const valueSpl = (spl[1] ?? '').split('|');
  return {
    condition: valueSpl[0] ?? '',
    conditionType: spl[0] ?? '',
    conditionValue: valueSpl[1] ?? '',
  };
}

/** 组装 skipCondition（与上游 skip.vue watch 一致） */
export function buildSkipCondition(parts: {
  condition?: string;
  conditionType?: string;
  conditionValue?: string;
}): string {
  const { condition, conditionType, conditionValue } = parts;
  if (!conditionType) return '';
  let result = `${conditionType}@@`;
  if (!isExpressionConditionType(conditionType)) {
    result += `${condition ?? ''}|`;
  }
  return result + (conditionValue ?? '');
}

/** 会签比例拆解结果 */
export interface NodeRatioParts {
  nodeRatioType: string;
  nodeRatioValue: string;
}

/** 解析 nodeRatio：`passCount=n` / `rejectCount=n` / `spel@@expr` / 纯数字（passRatio） */
export function parseNodeRatio(nodeRatio?: string): NodeRatioParts {
  if (!nodeRatio) return { nodeRatioType: 'passRatio', nodeRatioValue: '' };
  if (/^(passCount|rejectCount)/.test(nodeRatio)) {
    const [type, value] = nodeRatio.split('=');
    return { nodeRatioType: type ?? '', nodeRatioValue: value ?? '' };
  }
  if (/^(spel|default|snel)/.test(nodeRatio)) {
    const [type, value] = nodeRatio.split('@@');
    return { nodeRatioType: type ?? '', nodeRatioValue: value ?? '' };
  }
  return { nodeRatioType: 'passRatio', nodeRatioValue: nodeRatio };
}

/** 组装 nodeRatio（与上游 between.vue watch 一致） */
export function buildNodeRatio(type?: string, value?: string): string {
  if (!type) return '';
  const v = value ?? '';
  if (/^(passCount|rejectCount)/.test(type)) return `${type}=${v}`;
  if (/^(spel|default|snel)/.test(type)) return `${type}@@${v}`;
  return v;
}

/** 由 nodeRatio 推断协作方式：1或签（0）/2票签（其他非空）/3会签（100）/4顺签（@sequence 后缀） */
export function collaborativeWayFromRatio(nodeRatio?: string): string {
  if (nodeRatio?.trim().endsWith('@sequence')) return '4';
  const ratio = nodeRatio || '0';
  const num = Number.parseFloat(ratio);
  if (num === 0) return '1';
  if (num === 100) return '3';
  return nodeRatio ? '2' : '1';
}

/** 监听器行 */
export interface ListenerRow {
  listenerPath?: string;
  listenerType?: string;
}

/** 解析监听器：type 逗号分隔、path @@ 分隔，按序配对 */
export function parseListenerRows(
  listenerType?: string,
  listenerPath?: string,
): ListenerRow[] {
  if (!listenerType) return [];
  const types = listenerType.split(',');
  const paths = listenerPath ? listenerPath.split('@@') : [];
  return types.map((type, index) => ({
    listenerType: type,
    listenerPath: paths[index],
  }));
}

/** 监听器类型拼接（逗号） */
export function joinListenerType(rows: ListenerRow[]): string {
  return rows.map((row) => row.listenerType ?? '').join(',');
}

/** 监听器路径拼接（@@） */
export function joinListenerPath(rows: ListenerRow[]): string {
  return rows.map((row) => row.listenerPath ?? '').join('@@');
}

/** 权限标识入库值 → 表单数组（空值给一个空行，与上游 between.getPermissionFlag 一致） */
export function parsePermissionFlag(
  permissionFlag?: string | string[],
): string[] {
  if (Array.isArray(permissionFlag)) return permissionFlag;
  return typeof permissionFlag === 'string' && permissionFlag
    ? permissionFlag.split('@@')
    : [''];
}

/** 权限标识表单数组 → 入库值（过滤空项后 @@ 拼接） */
export function joinPermissionFlag(flags: string[]): string {
  return flags.filter((flag) => flag).join('@@');
}

/** 扩展项字典条目（node-ext 下发） */
export interface ExtDictItem {
  label: string;
  selected: boolean;
  value: string;
}

/** 扩展项描述（node-ext 下发 childs 子集） */
export interface ExtChildItem {
  code?: string;
  dict?: ExtDictItem[];
  multiple?: boolean;
  type: number;
}

/**
 * 初始化扩展属性默认值（与上游 between.getNodeExt 一致）：
 * 下拉/选择框（type 3/4）未赋值时按 dict.selected 回填；多选兼容逗号分隔字符串。
 */
export function initExtDefaults(
  ext: Record<string, unknown>,
  childs: ExtChildItem[],
): Record<string, unknown> {
  const result = { ...ext };
  for (const item of childs) {
    if (![3, 4].includes(item.type) || !item.dict || !item.code) continue;
    const code = item.code;
    if (result[code] === undefined) {
      if (item.multiple) {
        result[code] = item.dict
          .filter((dict) => dict.selected)
          .map((dict) => String(dict.value));
      } else {
        const selected = item.dict.find((dict) => dict.selected);
        result[code] = selected ? String(selected.value) : null;
      }
    } else if (item.multiple) {
      const value = result[code];
      result[code] = value
        ? Array.isArray(value)
          ? value
          : String(value).split(',')
        : [];
    }
  }
  return result;
}

/**
 * 节点事件四字段（DefJson 原样字段名）。
 *
 * 设计器不提供事件编辑 UI，但必须原样透传：后端 FlowDefinitionJson 的
 * ToEntities/FromEntities 已双向映射这四个字段，前端一旦丢弃就等于"打开保存一次即永久丢失事件配置"。
 */
export const NODE_EVENT_FIELDS = [
  'eventType',
  'eventName',
  'attachedToNodeCode',
  'interrupting',
] as const;

export type NodeEventFields = Partial<
  Record<(typeof NODE_EVENT_FIELDS)[number], string>
>;

/** 从节点对象中提取四个事件字段（空值不保留，便于判定"是否存在事件配置"） */
export function pickNodeEvent(
  source?: null | Record<string, unknown>,
): NodeEventFields {
  const result: NodeEventFields = {};
  if (!source) {
    return result;
  }
  for (const field of NODE_EVENT_FIELDS) {
    const value = source[field];
    if (value !== undefined && value !== null && String(value).trim() !== '') {
      result[field] = String(value).trim();
    }
  }
  return result;
}

/** 是否存在任一事件字段 */
export function hasNodeEvent(source?: null | Record<string, unknown>): boolean {
  return Object.keys(pickNodeEvent(source)).length > 0;
}

/**
 * 事件只读提示文案（两套设计器共用）。
 *
 * 经典设计器与 MIMIC 面板都展示同一句话；共用此函数可避免"一处改了键名、另一处仍读短键名"
 * 导致提示条静默失效（字段名必须与 {@link NODE_EVENT_FIELDS} 一致）。
 */
export function formatNodeEventLabel(event?: NodeEventFields | null): string {
  if (!event?.eventType) {
    return '';
  }
  const parts = [event.eventType];
  if (event.eventName) {
    parts.push(`事件名 ${event.eventName}`);
  }
  if (event.attachedToNodeCode) {
    parts.push(`挂载于 ${event.attachedToNodeCode}`);
  }
  parts.push(event.interrupting === 'Y' ? '中断' : '非中断');
  return parts.join('，');
}

/**
 * 保存兜底：把「原始 DefJson 中存在、序列化结果缺失」的事件字段按 nodeCode 合并回去。
 *
 * 两套设计器各自的 parse/serialize 都可能有遗漏，这一层白名单合并是最后防线；
 * 未来新增需要透传的字段，只需扩 <see cref="NODE_EVENT_FIELDS"/>。
 * 注意：按 nodeCode 匹配，设计器里改了节点编码会被视为"新节点"（与"删旧建新"语义一致）。
 */
export function mergeNodeEvents<T extends { nodeList?: unknown[] }>(
  original: null | T | undefined,
  next: T,
): T {
  const originalNodes = original?.nodeList ?? [];
  const nextNodes = next.nodeList ?? [];
  if (originalNodes.length === 0 || nextNodes.length === 0) {
    return next;
  }

  const byCode = new Map<string, Record<string, unknown>>();
  for (const raw of originalNodes) {
    if (!raw || typeof raw !== 'object') {
      continue;
    }
    const node = raw as Record<string, unknown>;
    if (node.nodeCode) {
      byCode.set(String(node.nodeCode), node);
    }
  }

  for (const raw of nextNodes) {
    if (!raw || typeof raw !== 'object') {
      continue;
    }
    const node = raw as Record<string, unknown>;
    const source = node.nodeCode
      ? byCode.get(String(node.nodeCode))
      : undefined;
    if (!source) {
      continue;
    }
    const event = pickNodeEvent(source);
    for (const field of NODE_EVENT_FIELDS) {
      const value = event[field];
      if (value && !node[field]) {
        node[field] = value;
      }
    }
  }
  return next;
}

/** 通过率校验（passRatio）：0.001~100，最多三位小数 */
export function validatePassRatio(value?: string): null | string {
  if (value === '' || value === undefined || value === null) {
    return '请输入通过率';
  }
  const num = Number(value);
  if (Number.isNaN(num)) return '请输入有效数字';
  if (num < 0.001 || num > 100) return '通过率必须在0.001-100之间';
  if (!/^\d+(\.\d{1,3})?$/.test(value)) return '通过率最多保留三位小数';
  return null;
}

/** 固定人数校验（passCount/rejectCount）：正整数 */
export function validatePassCount(value?: string): null | string {
  if (value === '' || value === undefined || value === null) {
    return '请输入固定人数';
  }
  const cleaned = value
    .replaceAll('passCount', '')
    .replaceAll('rejectCount', '')
    .replaceAll('=', '')
    .trim();
  return /^[1-9]\d*$/.test(cleaned) ? null : '请输入正整数';
}

/** 表达式校验：default 须 ${...}，spel/snel 须 #{...} */
export function validateExpression(
  type: string,
  value?: string,
): null | string {
  const cleaned = (value ?? '')
    .replace(`${type}@@`, '')
    .replaceAll('=', '')
    .trim();
  if (type === 'default') {
    if (!cleaned) return '请输入默认表达式';
    return /^\$\{.*\}$/.test(cleaned)
      ? null
      : '默认表达式必须以${开头，以}结尾';
  }
  if (!cleaned) return `请输入${type}表达式`;
  return /^#\{.*\}$/.test(cleaned)
    ? null
    : `${type}表达式必须以#{开头，以}结尾`;
}

/** 票签策略输入提示 */
export function nodeRatioPlaceholder(type?: string): string {
  switch (type) {
    case 'default': {
      return '请输入默认表达式,格式如: ${flag > 4}';
    }
    case 'passCount': {
      return '请输入固定通过人数，类型为正整数';
    }
    case 'passRatio': {
      return '请输入通过率(0.001-100)';
    }
    case 'rejectCount': {
      return '请输入固定驳回人数，类型为正整数';
    }
    case 'snel': {
      return '请输入snel表达式，格式如: #{@user.eval(flag)}';
    }
    case 'spel': {
      return '请输入spel表达式，格式如: #{@user.eval(#flag)}';
    }
    default: {
      return '请输入';
    }
  }
}

/** 跳转条件输入提示 */
export function skipConditionPlaceholder(type?: string): string {
  switch (type) {
    case 'default': {
      return '请输入默认表达式,格式如: ${flag == 5 && flag > 4}';
    }
    case 'snel': {
      return '请输入snel表达式，格式如: #{@user.eval(flag)}';
    }
    case 'spel': {
      return '请输入spel表达式，格式如: #{@user.eval(#flag)}';
    }
    default: {
      return '请输入';
    }
  }
}

/**
 * 已知按钮权限扩展项的业务文案。
 *
 * node-ext 的 code 由后端下发；未识别的 code 不在表中，由 NodeExtList 兜底展示，
 * 避免把未知配置吞掉。
 */
export const BUTTON_PERMISSION_LABELS: Record<string, string> = {
  addSign: '加签',
  assign: '指派',
  back: '退回',
  cancel: '撤销',
  comment: '评论',
  copy: '抄送',
  delegate: '委托',
  pass: '通过',
  reduceSign: '减签',
  reject: '驳回',
  rollback: '回滚',
  save: '保存',
  sign: '签收',
  submit: '提交',
  takeBack: '拿回',
  terminate: '终止',
  transfer: '转办',
  urge: '催办',
};

/** 按钮权限业务文案；未知 code 回退为原值 */
export function permissionCodeLabel(code?: string): string {
  if (!code) return '';
  return BUTTON_PERMISSION_LABELS[code] ?? code;
}

/** 是否为已识别的按钮权限扩展项 */
export function isKnownPermissionCode(code?: string): boolean {
  return Boolean(code && code in BUTTON_PERMISSION_LABELS);
}
