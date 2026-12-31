/**
 * 时区数据与展示（纯函数，供公共组件与表单默认值复用）：
 * - 选项来源：浏览器 `Intl.supportedValuesOf('timeZone')` 的 IANA 全量列表，不支持时退化为常用清单；
 * - 偏移按「当前时刻」计算并缓存，仅作选择提示（夏令时会让同一时区在不同日期呈现不同偏移）；
 * - 展示形如 `上海 · Asia/Shanghai（UTC+08:00）`：本地化简名只覆盖常用时区，其余仅显示 IANA 标识。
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

/** 常用时区的展示简名对应的词条尾段，便于按语言搜索；缺失时只显示 IANA 标识 */
const CITY_NAME_KEYS: Record<string, string> = {
  'Africa/Cairo': 'cairo',
  'Africa/Johannesburg': 'johannesburg',
  'America/Chicago': 'chicago',
  'America/Denver': 'denver',
  'America/Los_Angeles': 'losAngeles',
  'America/New_York': 'newYork',
  'America/Sao_Paulo': 'saoPaulo',
  'Asia/Bangkok': 'bangkok',
  'Asia/Chongqing': 'chongqing',
  'Asia/Dubai': 'dubai',
  'Asia/Hong_Kong': 'hongKong',
  'Asia/Jakarta': 'jakarta',
  'Asia/Kolkata': 'kolkata',
  'Asia/Macau': 'macau',
  'Asia/Riyadh': 'riyadh',
  'Asia/Seoul': 'seoul',
  'Asia/Shanghai': 'shanghai',
  'Asia/Singapore': 'singapore',
  'Asia/Taipei': 'taipei',
  'Asia/Tokyo': 'tokyo',
  'Australia/Perth': 'perth',
  'Australia/Sydney': 'sydney',
  'Europe/Berlin': 'berlin',
  'Europe/London': 'london',
  'Europe/Madrid': 'madrid',
  'Europe/Moscow': 'moscow',
  'Europe/Paris': 'paris',
  'Europe/Rome': 'rome',
  'Pacific/Auckland': 'auckland',
  UTC: 'utc',
};

type TimeZoneTranslate = (
  key: string,
  params?: Record<string, unknown>,
) => string;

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

/** 时区展示文案：`上海 · Asia/Shanghai（UTC+08:00）`；未注入翻译函数时只显示 IANA 标识与偏移 */
export function getTimeZoneLabel(
  timeZone: string,
  t?: TimeZoneTranslate,
): string {
  const key = CITY_NAME_KEYS[timeZone];
  const cityName = key && t ? t(`ui.timeZoneSelect.cities.${key}`) : '';
  const offset = getTimeZoneOffset(timeZone);
  const head = cityName ? `${cityName} · ${timeZone}` : timeZone;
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

/** 时区下拉选项：值为 IANA 标识，文案含本地化简名与当前偏移，支持按任一关键字搜索 */
export function getTimeZoneOptions(t?: TimeZoneTranslate): TimeZoneOption[] {
  return listTimeZones().map((timeZone) => ({
    label: getTimeZoneLabel(timeZone, t),
    value: timeZone,
  }));
}
