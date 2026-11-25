const MONTH_NAMES: Record<string, number> = {
  APR: 4,
  AUG: 8,
  DEC: 12,
  FEB: 2,
  JAN: 1,
  JUL: 7,
  JUN: 6,
  MAR: 3,
  MAY: 5,
  NOV: 11,
  OCT: 10,
  SEP: 9,
};

const WEEK_NAMES: Record<string, number> = {
  FRI: 6,
  MON: 2,
  SAT: 7,
  SUN: 1,
  THU: 5,
  TUE: 3,
  WED: 4,
};

interface CronField {
  max: number;
  min: number;
  names?: Record<string, number>;
}

const CRON_FIELDS: CronField[] = [
  { min: 0, max: 59 },
  { min: 0, max: 59 },
  { min: 0, max: 23 },
  { min: 1, max: 31 },
  { min: 1, max: 12, names: MONTH_NAMES },
  // Quartz 的 1~7 分别对应周日到周六
  { min: 1, max: 7, names: WEEK_NAMES },
  { min: 1970, max: 2099 },
];

function parseCronValue(value: string, field: CronField) {
  const named = field.names?.[value.toUpperCase()];
  const parsed =
    named === undefined && /^\d+$/.test(value) ? Number(value) : named;
  return parsed !== undefined && parsed >= field.min && parsed <= field.max
    ? parsed
    : undefined;
}

function isValidCronField(text: string, field: CronField, fieldIndex: number) {
  if (text === '?') {
    return fieldIndex === 3 || fieldIndex === 5;
  }
  return text.split(',').every((part) => {
    const [base, stepText, extra] = part.split('/');
    if (!base) {
      return false;
    }
    if (
      extra !== undefined ||
      (stepText !== undefined && !/^\d+$/.test(stepText))
    ) {
      return false;
    }
    if (stepText !== undefined && Number(stepText) < 1) {
      return false;
    }
    if (base === '?') {
      return false;
    }
    if (base === '*') {
      return true;
    }
    if (
      fieldIndex === 3 &&
      /^(?:L|LW|L-\d{1,2}|\d{1,2}W|L-\d{1,2}W)$/.test(base)
    ) {
      const day = base.match(/\d{1,2}/)?.[0];
      return day === undefined || (Number(day) >= 1 && Number(day) <= 31);
    }
    if (fieldIndex === 5 && /^\d[#L]\d?$/.test(base)) {
      const day = Number(base[0]);
      if (day < 1 || day > 7) {
        return false;
      }
      return base[1] === 'L'
        ? base.length === 2
        : Number(base.slice(2)) >= 1 && Number(base.slice(2)) <= 5;
    }
    const range = base.split('-');
    if (range.length === 1) {
      const [only] = range;
      return only !== undefined && parseCronValue(only, field) !== undefined;
    }
    if (range.length !== 2) {
      return false;
    }
    const [startText, endText] = range;
    if (startText === undefined || endText === undefined) {
      return false;
    }
    const start = parseCronValue(startText, field);
    const end = parseCronValue(endText, field);
    return start !== undefined && end !== undefined && start <= end;
  });
}

/** 校验常用 Quartz cron（6 段，或带年份的 7 段），完整排期仍由服务端复核 */
export function isValidQuartzCron(value?: string) {
  const fields = value?.trim().split(/\s+/) ?? [];
  if (fields.length !== 6 && fields.length !== 7) {
    return false;
  }
  if ((fields[3] === '?') === (fields[5] === '?')) {
    return false;
  }
  return fields.every((field, index) => {
    const name = CRON_FIELDS[index];
    return name !== undefined && isValidCronField(field, name, index);
  });
}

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
