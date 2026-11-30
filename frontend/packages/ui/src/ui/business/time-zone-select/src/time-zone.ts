/**
 * 时区数据与展示（纯函数，供公共组件与表单默认值复用）：
 * - 选项来源：浏览器 `Intl.supportedValuesOf('timeZone')` 的 IANA 全量列表，不支持时退化为常用清单；
 * - 偏移按「当前时刻」计算并缓存，仅作选择提示（夏令时会让同一时区在不同日期呈现不同偏移）；
 * - 展示形如 `上海 · Asia/Shanghai（UTC+08:00）`：中文简名只覆盖常用时区，其余仅显示 IANA 标识。
 */

export interface TimeZoneOption {
  label: string;
  value: string;
}

/** 浏览器不支持 supportedValuesOf 时的兜底清单（覆盖常见业务时区，非全量） */
const FALLBACK_TIME_ZONES = [
  'UTC',
  'Asia/Shanghai',
  'Asia/Chongqing',
  'Asia/Hong_Kong',
  'Asia/Macau',
  'Asia/Taipei',
  'Asia/Tokyo',
  'Asia/Seoul',
  'Asia/Singapore',
  'Asia/Bangkok',
  'Asia/Jakarta',
  'Asia/Kolkata',
  'Asia/Dubai',
  'Asia/Riyadh',
  'Europe/London',
  'Europe/Paris',
  'Europe/Berlin',
  'Europe/Moscow',
  'Europe/Madrid',
  'Europe/Rome',
  'America/New_York',
  'America/Chicago',
  'America/Denver',
  'America/Los_Angeles',
  'America/Sao_Paulo',
  'Australia/Sydney',
  'Australia/Perth',
  'Pacific/Auckland',
  'Africa/Cairo',
  'Africa/Johannesburg',
];

/** 常用时区的中文简名，便于中文关键字搜索；缺失时只显示 IANA 标识 */
const ZH_NAMES: Record<string, string> = {
  'Africa/Cairo': '开罗',
  'Africa/Johannesburg': '约翰内斯堡',
  'America/Chicago': '芝加哥',
  'America/Denver': '丹佛',
  'America/Los_Angeles': '洛杉矶',
  'America/New_York': '纽约',
  'America/Sao_Paulo': '圣保罗',
  'Asia/Bangkok': '曼谷',
  'Asia/Chongqing': '重庆',
  'Asia/Dubai': '迪拜',
  'Asia/Hong_Kong': '香港',
  'Asia/Jakarta': '雅加达',
  'Asia/Kolkata': '印度',
  'Asia/Macau': '澳门',
  'Asia/Riyadh': '利雅得',
  'Asia/Seoul': '首尔',
  'Asia/Shanghai': '上海',
  'Asia/Singapore': '新加坡',
  'Asia/Taipei': '台北',
  'Asia/Tokyo': '东京',
  'Australia/Perth': '珀斯',
  'Australia/Sydney': '悉尼',
  'Europe/Berlin': '柏林',
  'Europe/London': '伦敦',
  'Europe/Madrid': '马德里',
  'Europe/Moscow': '莫斯科',
  'Europe/Paris': '巴黎',
  'Europe/Rome': '罗马',
  'Pacific/Auckland': '奥克兰',
  UTC: '协调世界时',
};

const offsetCache = new Map<string, string>();
let cachedTimeZones: string[] | undefined;

/** 前端运行时（浏览器）所在时区；无法获取时退化为 UTC */
export function getRuntimeTimeZone(): string {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
  } catch {
    return 'UTC';
  }
}

/** 规范化 Intl 返回的偏移文案：`GMT`/`GMT+8`/`GMT+08:00` → `UTC+00:00`/`UTC+08:00` */
function normalizeOffset(name: string): string {
  if (!name) {
    return '';
  }
  if (name === 'GMT' || name === 'UTC') {
    return 'UTC+00:00';
  }
  const match = name.match(/^(?:GMT|UTC)([+-])(\d{1,2})(?::?(\d{2}))?$/);
  if (!match) {
    return '';
  }
  const sign = match[1] ?? '+';
  const hours = (match[2] ?? '0').padStart(2, '0');
  const minutes = match[3] ?? '00';
  return `UTC${sign}${hours}:${minutes}`;
}

/** 时区当前 UTC 偏移（如 `UTC+08:00`）；非法时区返回空串 */
export function getTimeZoneOffset(timeZone: string): string {
  const cached = offsetCache.get(timeZone);
  if (cached !== undefined) {
    return cached;
  }
  let offset = '';
  // longOffset 为 ES2022 能力，部分旧内核只支持 shortOffset，故逐个降级
  for (const offsetType of ['longOffset', 'shortOffset'] as const) {
    try {
      const parts = new Intl.DateTimeFormat('en-US', {
        timeZone,
        timeZoneName: offsetType,
      }).formatToParts(new Date());
      const name = parts.find((part) => part.type === 'timeZoneName')?.value;
      offset = normalizeOffset(name ?? '');
      if (offset) {
        break;
      }
    } catch {
      offset = '';
    }
  }
  offsetCache.set(timeZone, offset);
  return offset;
}

/** 时区展示文案：`上海 · Asia/Shanghai（UTC+08:00）` */
export function getTimeZoneLabel(timeZone: string): string {
  const zhName = ZH_NAMES[timeZone];
  const offset = getTimeZoneOffset(timeZone);
  const head = zhName ? `${zhName} · ${timeZone}` : timeZone;
  return offset ? `${head}（${offset}）` : head;
}

/** IANA 时区全量列表（升序，含 UTC 与运行时所在时区） */
export function listTimeZones(): string[] {
  if (cachedTimeZones) {
    return cachedTimeZones;
  }
  let zones: string[] = [];
  const intl = Intl as typeof Intl & {
    supportedValuesOf?: (key: string) => string[];
  };
  if (typeof intl.supportedValuesOf === 'function') {
    try {
      zones = intl.supportedValuesOf('timeZone');
    } catch {
      zones = [];
    }
  }
  if (zones.length === 0) {
    zones = [...FALLBACK_TIME_ZONES];
  }
  // supportedValuesOf 不返回 UTC，且运行时自定义时区可能不在清单内，统一补齐
  zones.push('UTC', getRuntimeTimeZone());
  cachedTimeZones = [...new Set(zones)].sort((left, right) =>
    left.localeCompare(right),
  );
  return cachedTimeZones;
}

/** 时区下拉选项：值为 IANA 标识，文案含中文简名与当前偏移，支持按任一关键字搜索 */
export function getTimeZoneOptions(): TimeZoneOption[] {
  return listTimeZones().map((timeZone) => ({
    label: getTimeZoneLabel(timeZone),
    value: timeZone,
  }));
}
