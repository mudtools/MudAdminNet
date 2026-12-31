/**
 * 表单公式（rule.calculate）前端求值：
 * - 与后端 WorkflowCondition 共用同一表达式子集（算术 + 白名单函数），不执行任意脚本；
 * - 前端重算只服务交互体验，发起/办理时服务端会按同一表达式再次重算并覆盖提交值；
 * - 支持 #{表达式} / ${变量} 与裸字段名引用。
 */

import controlsManifest from './workflow-form-controls.json';

interface CalculateManifest {
  functions?: string[];
  keys?: string[];
}
const calculateManifest = (
  controlsManifest as { calculate?: CalculateManifest }
).calculate;

export const CALCULATE_KEYS: readonly string[] = calculateManifest?.keys ?? [
  'expr',
  'strict',
];

export const FORMULA_FUNCTIONS: readonly string[] =
  calculateManifest?.functions ?? [
    'abs',
    'concat',
    'dateDiff',
    'length',
    'lower',
    'max',
    'min',
    'round',
    'sum',
    'trim',
    'upper',
  ];

const FUNCTION_NAMES = new Set(
  FORMULA_FUNCTIONS.map((name) => name.toLowerCase()),
);

export interface FormulaDefinition {
  expr: string;
  field: string;
  references: string[];
  strict: boolean;
  visible: boolean;
}

type FormulaValue = boolean | null | number | string | undefined;

class FormulaError extends Error {}

type TokenKind =
  | 'and'
  | 'comma'
  | 'end'
  | 'eq'
  | 'false'
  | 'ge'
  | 'gt'
  | 'identifier'
  | 'le'
  | 'lparen'
  | 'lt'
  | 'minus'
  | 'neq'
  | 'not'
  | 'null'
  | 'number'
  | 'or'
  | 'percent'
  | 'plus'
  | 'rparen'
  | 'slash'
  | 'star'
  | 'string'
  | 'template'
  | 'true';

interface Token {
  kind: TokenKind;
  text: string;
}

const OPERATORS: [string, TokenKind][] = [
  ['&&', 'and'],
  ['||', 'or'],
  ['==', 'eq'],
  ['!=', 'neq'],
  ['<>', 'neq'],
  ['>=', 'ge'],
  ['<=', 'le'],
  ['!', 'not'],
  ['>', 'gt'],
  ['<', 'lt'],
  ['(', 'lparen'],
  [')', 'rparen'],
  [',', 'comma'],
  ['=', 'eq'],
  ['+', 'plus'],
  ['-', 'minus'],
  ['*', 'star'],
  ['/', 'slash'],
  ['%', 'percent'],
];

function findTemplateEnd(text: string, start: number): number {
  let depth = 0;
  let quote = '';
  for (let index = start; index < text.length; index += 1) {
    const current = text.charAt(index);
    if (quote) {
      if (current === quote) {
        quote = '';
      }
      continue;
    }
    if (current === "'" || current === '"') {
      quote = current;
      continue;
    }
    if (current === '{') {
      depth += 1;
      continue;
    }
    if (current === '}' && depth === 0) {
      return index;
    }
    if (current === '}') {
      depth -= 1;
    }
  }
  return -1;
}

function tokenize(expression: string): Token[] {
  const tokens: Token[] = [];
  let index = 0;
  while (index < expression.length) {
    const current = expression.charAt(index);
    if (/\s/.test(current)) {
      index += 1;
      continue;
    }
    const previous = tokens.at(-1);
    if (
      /\d/.test(current) ||
      (current === '-' &&
        /\d/.test(expression[index + 1] ?? '') &&
        (!previous ||
          !['identifier', 'number', 'rparen', 'string'].includes(
            previous.kind,
          )))
    ) {
      const start = index;
      index += 1;
      while (
        index < expression.length &&
        /[\d.]/.test(expression[index] ?? '')
      ) {
        index += 1;
      }
      tokens.push({ kind: 'number', text: expression.slice(start, index) });
      continue;
    }
    if (current === "'" || current === '"') {
      const quote = current;
      index += 1;
      let value = '';
      let closed = false;
      while (index < expression.length) {
        const char = expression[index];
        if (char === undefined) {
          break;
        }
        if (char === quote) {
          index += 1;
          closed = true;
          break;
        }
        value += char;
        index += 1;
      }
      if (!closed) {
        throw new FormulaError('公式字符串缺少结束引号');
      }
      tokens.push({ kind: 'string', text: value });
      continue;
    }
    if ((current === '#' || current === '$') && expression[index + 1] === '{') {
      const end = findTemplateEnd(expression, index + 2);
      if (end < 0) {
        throw new FormulaError(`公式模板缺少右括号[${expression}]`);
      }
      const inner = expression.slice(index + 2, end).trim();
      tokens.push({ kind: 'template', text: current + inner });
      index = end + 1;
      continue;
    }
    if (
      current === '#' ||
      current === '$' ||
      current === '@' ||
      /[A-Za-z_]/.test(current)
    ) {
      const start = index;
      index += 1;
      while (
        index < expression.length &&
        /[A-Za-z0-9_.]/.test(expression.charAt(index))
      ) {
        index += 1;
      }
      const word = expression.slice(start, index);
      const keyword = word.toLowerCase();
      if (keyword === 'true') {
        tokens.push({ kind: 'true', text: word });
      } else if (keyword === 'false') {
        tokens.push({ kind: 'false', text: word });
      } else if (keyword === 'null') {
        tokens.push({ kind: 'null', text: word });
      } else if (keyword === 'and') {
        tokens.push({ kind: 'and', text: word });
      } else if (keyword === 'or') {
        tokens.push({ kind: 'or', text: word });
      } else if (keyword === 'not') {
        tokens.push({ kind: 'not', text: word });
      } else {
        tokens.push({ kind: 'identifier', text: word });
      }
      continue;
    }
    const matched = OPERATORS.find(([text]) =>
      expression.startsWith(text, index),
    );
    if (!matched) {
      throw new FormulaError(`公式表达式包含无法识别的字符[${current}]`);
    }
    tokens.push({ kind: matched[1], text: matched[0] });
    index += matched[0].length;
  }
  return tokens;
}

function toNumber(value: FormulaValue): number {
  if (typeof value === 'number' && Number.isFinite(value)) {
    return value;
  }
  if (typeof value === 'string' && value.trim() !== '') {
    const parsed = Number(value);
    if (Number.isFinite(parsed)) {
      return parsed;
    }
  }
  throw new FormulaError('算术运算两侧必须为数字');
}

function toText(value: FormulaValue): string {
  if (value === null || value === undefined) {
    return '';
  }
  return String(value);
}

function asBool(value: FormulaValue): boolean {
  if (value === null || value === undefined) {
    return false;
  }
  if (typeof value === 'boolean') {
    return value;
  }
  if (typeof value === 'number') {
    return value !== 0;
  }
  if (typeof value === 'string') {
    return value.length > 0;
  }
  return true;
}

function readDate(value: FormulaValue, text: string): number {
  if (typeof value !== 'string') {
    throw new FormulaError(`函数[${text}]的日期参数格式非法`);
  }
  const parsed = new Date(value.replace(' ', 'T'));
  if (Number.isNaN(parsed.getTime())) {
    throw new FormulaError(`函数[${text}]的日期参数格式非法`);
  }
  return parsed.getTime();
}

interface ParserContext {
  values: Record<string, unknown>;
  validateOnly: boolean;
  allowBeanCalls?: boolean;
}

class FormulaParser {
  private readonly context: ParserContext;
  private position = 0;
  private readonly tokens: Token[];

  constructor(expression: string, context: ParserContext) {
    this.tokens = tokenize(expression);
    this.context = context;
  }

  parse(): FormulaValue {
    const value = this.parseOr();
    if (this.current().kind !== 'end') {
      throw new FormulaError(`公式表达式存在多余内容[${this.current().text}]`);
    }
    return value;
  }

  private areEqual(left: FormulaValue, right: FormulaValue): boolean {
    if (
      left === null ||
      left === undefined ||
      right === null ||
      right === undefined
    ) {
      return (left ?? null) === (right ?? null);
    }
    if (typeof left === 'number' || typeof right === 'number') {
      const a = Number(left);
      const b = Number(right);
      if (Number.isFinite(a) && Number.isFinite(b)) {
        return a === b;
      }
    }
    return String(left) === String(right);
  }

  private arithmetic(
    kind: TokenKind,
    left: FormulaValue,
    right: FormulaValue,
  ): FormulaValue {
    if (this.context.validateOnly) {
      return 0;
    }
    if (
      kind === 'plus' &&
      (typeof left === 'string' || typeof right === 'string')
    ) {
      return `${toText(left)}${toText(right)}`;
    }
    const a = toNumber(left);
    const b = toNumber(right);
    switch (kind) {
      case 'minus':
        return a - b;
      case 'plus':
        return a + b;
      case 'slash':
        if (b === 0) {
          throw new FormulaError('算术表达式不能除以零');
        }
        return a / b;
      case 'star':
        return a * b;
      default:
        if (b === 0) {
          throw new FormulaError('算术表达式不能对零取余');
        }
        return a % b;
    }
  }

  private callFunction(
    name: string,
    text: string,
    args: FormulaValue[],
  ): FormulaValue {
    switch (name) {
      case 'abs':
        return Math.abs(toNumber(args[0]));
      case 'concat':
        return args.map(toText).join('');
      case 'length':
        return toText(args[0]).length;
      case 'lower':
        return toText(args[0]).toLowerCase();
      case 'max':
        return Math.max(...args.map(toNumber));
      case 'min':
        return Math.min(...args.map(toNumber));
      case 'round': {
        const digits = args.length > 1 ? toNumber(args[1]) : 0;
        if (!Number.isInteger(digits) || digits < 0 || digits > 28) {
          throw new FormulaError(`函数[${text}]的小数位数必须在 0~28 之间`);
        }
        const factor = 10 ** digits;
        return Math.round(toNumber(args[0]) * factor) / factor;
      }
      case 'sum':
        return args.map(toNumber).reduce((total, item) => total + item, 0);
      case 'trim':
        return toText(args[0]).trim();
      case 'upper':
        return toText(args[0]).toUpperCase();
      default: {
        const left = readDate(args[0], text);
        const right = readDate(args[1], text);
        const unit = toText(args[2] ?? 'day')
          .trim()
          .toLowerCase();
        const span = right - left;
        switch (unit) {
          case 'day':
            return span / 86_400_000;
          case 'hour':
            return span / 3_600_000;
          case 'minute':
            return span / 60_000;
          case 'second':
            return span / 1000;
          default:
            throw new FormulaError(
              `函数[${text}]的日期单位仅支持 day/hour/minute/second`,
            );
        }
      }
    }
  }

  private compare(
    kind: TokenKind,
    left: FormulaValue,
    right: FormulaValue,
  ): boolean {
    if (kind === 'eq' || kind === 'neq') {
      const equal = this.areEqual(left, right);
      return kind === 'eq' ? equal : !equal;
    }
    if (this.context.validateOnly) {
      return false;
    }
    const a = toNumber(left);
    const b = toNumber(right);
    switch (kind) {
      case 'ge':
        return a >= b;
      case 'gt':
        return a > b;
      case 'lt':
        return a < b;
      default:
        return a <= b;
    }
  }

  private current(): Token {
    return this.tokens[this.position] ?? { kind: 'end', text: '' };
  }

  private evaluateTemplate(token: string): FormulaValue {
    const prefix = token[0];
    const inner = token.slice(1).trim();
    if (!inner) {
      throw new FormulaError('公式模板内容不能为空');
    }
    if (prefix === '#') {
      const value = new FormulaParser(inner, this.context).parse();
      return this.context.validateOnly ? undefined : value;
    }
    return this.context.validateOnly ? undefined : (this.lookup(inner) ?? null);
  }

  private expect(kind: TokenKind) {
    if (!this.match(kind)) {
      throw new FormulaError('公式表达式括号不匹配');
    }
  }

  private invokeFunction(text: string): FormulaValue {
    const name = text.trim().toLowerCase();
    if (text.startsWith('@')) {
      if (!this.context.validateOnly || !this.context.allowBeanCalls) {
        throw new FormulaError('公式表达式不支持 Bean 调用');
      }
      if (!/^@[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)+$/.test(text)) {
        throw new FormulaError(`Bean 调用格式非法[${text}]`);
      }
      if (!this.match('rparen')) {
        do {
          this.parseOr();
        } while (this.match('comma'));
        this.expect('rparen');
      }
      return undefined;
    }
    if (!FUNCTION_NAMES.has(name)) {
      throw new FormulaError(`不支持的函数[${text}]`);
    }
    const args: FormulaValue[] = [];
    if (!this.match('rparen')) {
      do {
        args.push(this.parseOr());
      } while (this.match('comma'));
      this.expect('rparen');
    }
    this.validateArgumentCount(name, text, args.length);
    if (this.context.validateOnly) {
      return undefined;
    }
    return this.callFunction(name, text, args);
  }

  private lookup(text: string): FormulaValue {
    if (text.startsWith('@')) {
      throw new FormulaError('公式表达式不支持 Bean 调用');
    }
    const key = text.replace(/^[#$]+/, '');
    if (this.context.validateOnly) {
      return undefined;
    }
    const value = this.context.values[key];
    return value as FormulaValue;
  }

  private match(kind: TokenKind): boolean {
    if (this.current().kind !== kind) {
      return false;
    }
    this.position += 1;
    return true;
  }

  private next(): Token {
    const token = this.current();
    this.position += 1;
    return token;
  }

  private parseAdditive(): FormulaValue {
    let left = this.parseMultiplicative();
    while (this.current().kind === 'plus' || this.current().kind === 'minus') {
      const kind = this.current().kind;
      this.position += 1;
      const right = this.parseMultiplicative();
      left = this.arithmetic(kind, left, right);
    }
    return left;
  }

  private parseAnd(): FormulaValue {
    let left = this.parseUnary();
    while (this.match('and')) {
      const right = this.parseUnary();
      left = asBool(left) && asBool(right);
    }
    return left;
  }

  private parseComparison(): FormulaValue {
    const left = this.parseAdditive();
    const token = this.current();
    if (!['eq', 'ge', 'gt', 'le', 'lt', 'neq'].includes(token.kind)) {
      return left;
    }
    this.position += 1;
    const right = this.parseAdditive();
    return this.compare(token.kind, left, right);
  }

  private parseMultiplicative(): FormulaValue {
    let left = this.parsePrimary();
    while (['percent', 'slash', 'star'].includes(this.current().kind)) {
      const kind = this.current().kind;
      this.position += 1;
      const right = this.parsePrimary();
      left = this.arithmetic(kind, left, right);
    }
    return left;
  }

  private parseOr(): FormulaValue {
    let left = this.parseAnd();
    while (this.match('or')) {
      const right = this.parseAnd();
      left = asBool(left) || asBool(right);
    }
    return left;
  }

  private parsePrimary(): FormulaValue {
    if (this.match('lparen')) {
      const value = this.parseOr();
      this.expect('rparen');
      return value;
    }
    const token = this.next();
    switch (token.kind) {
      case 'false':
        return false;
      case 'identifier':
        if (this.current().kind === 'lparen') {
          this.position += 1;
          return this.invokeFunction(token.text);
        }
        return this.lookup(token.text);
      case 'null':
        return null;
      case 'number':
        return Number(token.text);
      case 'string':
        return token.text;
      case 'template':
        return this.evaluateTemplate(token.text);
      case 'true':
        return true;
      default:
        throw new FormulaError(`公式表达式无法解析[${token.text}]`);
    }
  }

  private parseUnary(): FormulaValue {
    if (this.match('not')) {
      return !asBool(this.parseUnary());
    }
    return this.parseComparison();
  }

  private validateArgumentCount(name: string, text: string, count: number) {
    const valid =
      name === 'concat'
        ? true
        : name === 'upper' ||
            name === 'lower' ||
            name === 'trim' ||
            name === 'length' ||
            name === 'abs'
          ? count === 1
          : name === 'round'
            ? count === 1 || count === 2
            : name === 'min' || name === 'max'
              ? count >= 2
              : name === 'sum'
                ? count >= 1
                : count === 2 || count === 3;
    if (!valid) {
      throw new FormulaError(`函数[${text}]的参数个数不正确`);
    }
  }
}

/** 提取表达式引用的字段名（函数名、字面量与 Bean 调用除外） */
export function extractFormulaReferences(expression: string): string[] {
  const result = new Set<string>();
  const collect = (text: string) => {
    const tokens = tokenize(text);
    for (let index = 0; index < tokens.length; index += 1) {
      const token = tokens[index];
      if (!token) {
        continue;
      }
      if (token.kind === 'template') {
        collect(token.text.slice(1).trim());
        continue;
      }
      if (token.kind !== 'identifier' || token.text.startsWith('@')) {
        continue;
      }
      if (tokens[index + 1]?.kind === 'lparen') {
        continue;
      }
      const name = token.text.replace(/^[#$]+/, '');
      if (name) {
        result.add(name);
      }
    }
  };
  if (expression.trim()) {
    try {
      collect(unwrap(expression.trim()));
    } catch {
      // 语法错误由 validateFormulaExpression 报告；这里只负责引用提取
    }
  }
  return [...result];
}

function unwrap(expression: string): string {
  const text = expression;
  if (
    (text.startsWith('${') || text.startsWith('#{')) &&
    text.endsWith('}') &&
    text.length > 3
  ) {
    return text.slice(2, -1).trim();
  }
  return text;
}

/** 保存期校验：返回中文错误文案，null 表示通过；工作流表达式可显式放行 Bean 调用。 */
export function validateFormulaExpression(
  expression: string,
  options: { allowBeanCalls?: boolean } = {},
): null | string {
  const text = expression.trim();
  if (!text) {
    return '公式表达式不能为空';
  }
  if (text.length > 512) {
    return '公式表达式超过 512 个字符';
  }
  try {
    new FormulaParser(unwrap(text), {
      values: {},
      validateOnly: true,
      allowBeanCalls: options.allowBeanCalls,
    }).parse();
    return null;
  } catch (error) {
    return error instanceof FormulaError ? error.message : '公式表达式非法';
  }
}

export interface FormulaEvaluation {
  reason?: string;
  value?: FormulaValue;
}

/** 求值公式（引用由调用方保证已存在）；失败返回 reason */
export function evaluateFormula(
  expression: string,
  values: Record<string, unknown>,
): FormulaEvaluation {
  try {
    return {
      value: new FormulaParser(unwrap(expression.trim()), {
        values,
        validateOnly: false,
      }).parse(),
    };
  } catch (error) {
    return {
      reason: error instanceof FormulaError ? error.message : '公式计算失败',
    };
  }
}

interface FormulaRuleNode {
  calculate?: { expr?: unknown; strict?: unknown };
  children?: unknown[];
  display?: unknown;
  field?: unknown;
  hidden?: unknown;
}

/** 收集根层公式定义（布局容器 children 同层展开） */
export function collectFormulaDefinitions(
  nodes: unknown[],
  target: FormulaDefinition[] = [],
): FormulaDefinition[] {
  for (const raw of Array.isArray(nodes) ? nodes : []) {
    if (!raw || typeof raw !== 'object' || Array.isArray(raw)) {
      continue;
    }
    const node = raw as FormulaRuleNode;
    if (Array.isArray(node.children)) {
      collectFormulaDefinitions(node.children, target);
    }
    const expression = node.calculate?.expr;
    if (typeof node.field !== 'string' || typeof expression !== 'string') {
      continue;
    }
    target.push({
      expr: expression,
      field: node.field,
      references: extractFormulaReferences(expression),
      strict: node.calculate?.strict === true,
      visible: node.display !== false && node.hidden !== true,
    });
  }
  return target;
}

function orderDefinitions(
  definitions: FormulaDefinition[],
): FormulaDefinition[] {
  const byField = new Map(definitions.map((item) => [item.field, item]));
  const ordered: FormulaDefinition[] = [];
  const visiting = new Set<string>();
  const visited = new Set<string>();
  const visit = (definition: FormulaDefinition) => {
    if (visited.has(definition.field)) {
      return;
    }
    if (visiting.has(definition.field)) {
      return; // 循环在保存期已拒绝，运行期跳过避免死循环
    }
    visiting.add(definition.field);
    for (const reference of definition.references) {
      const dependency = byField.get(reference);
      if (dependency) {
        visit(dependency);
      }
    }
    visiting.delete(definition.field);
    visited.add(definition.field);
    ordered.push(definition);
  };
  definitions.forEach(visit);
  return ordered;
}

function isEmptyValue(value: unknown): boolean {
  if (value === null || value === undefined) {
    return true;
  }
  if (typeof value === 'string') {
    return value.trim().length === 0;
  }
  return false;
}

function sameValue(left: unknown, right: unknown): boolean {
  if (isEmptyValue(left) && isEmptyValue(right)) {
    return true;
  }
  if (typeof left === 'number' || typeof right === 'number') {
    const a = Number(left);
    const b = Number(right);
    if (Number.isFinite(a) && Number.isFinite(b)) {
      return a === b;
    }
  }
  return String(left) === String(right);
}

/**
 * 按依赖顺序重算公式字段，返回发生变化的字段（供 form-create setValue）。
 * 引用缺失时把目标置空；隐藏字段跳过；求值失败保留原值（服务端最终校验）。
 */
export function applyFormulaValues(
  nodes: unknown[],
  data: Record<string, unknown>,
): { changed: boolean; values: Record<string, unknown> } {
  const definitions = collectFormulaDefinitions(nodes);
  if (definitions.length === 0) {
    return { changed: false, values: {} };
  }
  const values: Record<string, unknown> = { ...(data ?? {}) };
  const changes: Record<string, unknown> = {};
  for (const definition of orderDefinitions(definitions)) {
    if (!definition.visible) {
      continue;
    }
    const missing = definition.references.some((reference) =>
      isEmptyValue(values[reference]),
    );
    if (missing) {
      if (!isEmptyValue(values[definition.field])) {
        values[definition.field] = null;
        changes[definition.field] = null;
      }
      continue;
    }
    const result = evaluateFormula(definition.expr, values);
    if (result.reason !== undefined) {
      continue;
    }
    if (!sameValue(values[definition.field], result.value)) {
      values[definition.field] = result.value ?? null;
      changes[definition.field] = result.value ?? null;
    }
  }
  return { changed: Object.keys(changes).length > 0, values: changes };
}
