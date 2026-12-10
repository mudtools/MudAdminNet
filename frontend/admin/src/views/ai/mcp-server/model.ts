import type {
  AiMcpServer,
  AiMcpServerDeletePayload,
  AiMcpServerPayload,
  AiMcpServerProbePayload,
  AiMcpServerStatus,
} from '@/api/ai/mcp-server/model';

export interface AiMcpHeaderRow {
  key: string;
  value: string;
}

export interface AiMcpServerFormValues {
  id?: string;
  name: string;
  endpoint: string;
  /** auto / streamable_http / sse / stdio */
  transportType: string;
  command: string;
  arguments: string[];
  description: string;
  status: AiMcpServerStatus;
  version?: null | number;
  /** 仅用于展示已有请求头名称，不承载任何明文。 */
  existingHeaderNames: string[];
  headerRows: AiMcpHeaderRow[];
  clearHeaders: boolean;
  /** 仅用于展示已有环境变量名称，不承载任何明文。 */
  existingEnvironmentNames: string[];
  environmentRows: AiMcpHeaderRow[];
  clearEnvironment: boolean;
  /** 勾选的外部工具名；空数组 = 全量暴露（与后端 EnabledToolsJson 同口径） */
  enabledTools: string[];
}

export const MCP_STATUS_OPTIONS: { label: string; value: AiMcpServerStatus }[] =
  [
    { label: 'pages.ai.mcpServer.enabled', value: '0' },
    { label: 'pages.ai.mcpServer.disabled', value: '1' },
  ];

export const MAX_MCP_HEADERS = 30;

/** 传输类型（与后端 SysAiMcpServer.Transport* 一致）。 */
export const MCP_TRANSPORT_OPTIONS = [
  { label: 'pages.ai.mcpServer.transportAuto', value: 'auto' },
  {
    label: 'pages.ai.mcpServer.transportStreamableHttp',
    value: 'streamable_http',
  },
  { label: 'pages.ai.mcpServer.transportSse', value: 'sse' },
  { label: 'pages.ai.mcpServer.transportStdio', value: 'stdio' },
];

/** 校验错误只携带 i18n 键与插值参数，由组件层统一翻译，避免纯 TS 模块依赖 i18n 运行时。 */
export class AiMcpValidationError extends Error {
  constructor(
    readonly key: string,
    readonly params?: Record<string, unknown>,
  ) {
    super(key);
    this.name = 'AiMcpValidationError';
  }
}

type MessageTranslator = (
  key: string,
  params?: Record<string, unknown>,
) => string;

export function translateAiMcpError(
  error: unknown,
  t: MessageTranslator,
): string {
  if (error instanceof AiMcpValidationError) {
    return t(error.key, error.params);
  }
  return error instanceof Error ? error.message : '';
}

const HEADER_NAME_PATTERN = /^[!#$%&'*+\-.^_`|~0-9A-Za-z]+$/;
// HTTP 请求头允许 Tab，但不允许其余控制字符与换行。
function hasInvalidHeaderValueControlCharacter(value: string) {
  return [...value].some((character) => {
    const code = character.charCodeAt(0);
    return code <= 8 || (code >= 10 && code <= 31) || code === 127;
  });
}

export function createAiMcpServerFormValues(): AiMcpServerFormValues {
  return {
    name: '',
    endpoint: '',
    transportType: 'auto',
    command: '',
    arguments: [],
    description: '',
    status: '0',
    existingHeaderNames: [],
    headerRows: [],
    clearHeaders: false,
    existingEnvironmentNames: [],
    environmentRows: [],
    clearEnvironment: false,
    enabledTools: [],
  };
}

export function toAiMcpServerFormValues(
  record: AiMcpServer,
): AiMcpServerFormValues {
  return {
    ...createAiMcpServerFormValues(),
    id: String(record.id),
    name: record.name,
    endpoint: record.endpoint,
    transportType: record.transportType ?? 'auto',
    command: record.command ?? '',
    arguments: [...(record.arguments ?? [])],
    description: record.description ?? '',
    status: record.status,
    version: record.version,
    // 读模型没有请求头/环境变量明文，编辑时必须从空输入行开始。
    existingHeaderNames: [...record.headerNames],
    existingEnvironmentNames: [...(record.environmentNames ?? [])],
    enabledTools: [...(record.enabledTools ?? [])],
  };
}

export function validateAiMcpEndpoint(value: string): string | undefined {
  const endpoint = value.trim();
  if (!endpoint) {
    return 'pages.ai.mcpServer.endpointRequired';
  }
  if (endpoint.length > 500) {
    return 'pages.ai.mcpServer.endpointMaxLength';
  }
  try {
    const url = new URL(endpoint);
    if (url.protocol !== 'http:' && url.protocol !== 'https:') {
      return 'pages.ai.mcpServer.endpointProtocol';
    }
  } catch {
    return 'pages.ai.mcpServer.endpointInvalid';
  }
  return undefined;
}

function hasHeaderValue(rows: readonly AiMcpHeaderRow[]) {
  return rows.some((row) => row.key.trim() || row.value);
}

/**
 * 将用户新填写的请求头转换为整体替换字典。
 * 完全空白的行会被忽略；已有明文因无法回显，绝不参与合并。
 */
export function normalizeAiMcpHeaderRows(
  rows: readonly AiMcpHeaderRow[],
): null | Record<string, string> {
  const entries: [string, string][] = [];
  const seenNames = new Set<string>();

  for (const row of rows) {
    const name = row.key.trim();
    const value = row.value;
    if (!name && !value) {
      continue;
    }
    if (!name) {
      throw new AiMcpValidationError('pages.ai.mcpServer.headerNameRequired');
    }
    if (name.length > 1000) {
      throw new AiMcpValidationError('pages.ai.mcpServer.headerNameMaxLength');
    }
    if (!HEADER_NAME_PATTERN.test(name)) {
      throw new AiMcpValidationError('pages.ai.mcpServer.headerNameInvalid');
    }
    if (seenNames.has(name.toLowerCase())) {
      throw new AiMcpValidationError('pages.ai.mcpServer.headerNameDuplicate');
    }
    if (value.length > 1000) {
      throw new AiMcpValidationError(
        'pages.ai.mcpServer.headerValueMaxLength',
        { name },
      );
    }
    if (hasInvalidHeaderValueControlCharacter(value)) {
      throw new AiMcpValidationError('pages.ai.mcpServer.headerValueInvalid', {
        name,
      });
    }

    seenNames.add(name.toLowerCase());
    entries.push([name, value]);
  }

  if (entries.length > MAX_MCP_HEADERS) {
    throw new AiMcpValidationError('pages.ai.mcpServer.headersTooMany', {
      max: MAX_MCP_HEADERS,
    });
  }
  return entries.length > 0 ? Object.fromEntries(entries) : null;
}

function resolveFormHeaders(values: AiMcpServerFormValues) {
  const hasNewHeaders = hasHeaderValue(values.headerRows);
  if (values.clearHeaders && hasNewHeaders) {
    throw new AiMcpValidationError('pages.ai.mcpServer.headerConflict');
  }
  return values.clearHeaders
    ? null
    : normalizeAiMcpHeaderRows(values.headerRows);
}

const ENV_NAME_PATTERN = /^[A-Za-z_][A-Za-z0-9_]*$/;

/** 环境变量归一：空行忽略；名称必须是合法环境变量名。 */
function normalizeEnvironmentRows(
  rows: readonly AiMcpHeaderRow[],
): null | Record<string, string> {
  const entries: [string, string][] = [];
  for (const row of rows) {
    const name = row.key.trim();
    const value = row.value;
    if (!name && !value) {
      continue;
    }
    if (!name) {
      throw new AiMcpValidationError('pages.ai.mcpServer.envNameRequired');
    }
    if (!ENV_NAME_PATTERN.test(name)) {
      throw new AiMcpValidationError('pages.ai.mcpServer.envNameInvalid');
    }
    if (entries.some(([existing]) => existing === name)) {
      throw new AiMcpValidationError('pages.ai.mcpServer.envNameDuplicate');
    }
    if (value.length > 1000) {
      throw new AiMcpValidationError('pages.ai.mcpServer.envValueMaxLength', {
        name,
      });
    }
    entries.push([name, value]);
  }
  if (entries.length > MAX_MCP_HEADERS) {
    throw new AiMcpValidationError('pages.ai.mcpServer.envTooMany', {
      max: MAX_MCP_HEADERS,
    });
  }
  return entries.length > 0 ? Object.fromEntries(entries) : null;
}

/** stdio 字段校验：命令必填，参数条数与长度受限。 */
function validateStdio(values: AiMcpServerFormValues) {
  if (values.transportType !== 'stdio') {
    return;
  }
  const command = values.command.trim();
  if (!command) {
    throw new AiMcpValidationError('pages.ai.mcpServer.stdioCommandRequired');
  }
  if (command.length > 500) {
    throw new AiMcpValidationError('pages.ai.mcpServer.stdioCommandMaxLength');
  }
  if (values.arguments.length > 50) {
    throw new AiMcpValidationError('pages.ai.mcpServer.stdioArgumentsTooMany');
  }
  if (values.arguments.some((argument) => argument.length > 1000)) {
    throw new AiMcpValidationError('pages.ai.mcpServer.stdioArgumentMaxLength');
  }
}

function resolveFormEnvironment(values: AiMcpServerFormValues) {
  const hasNewEnvironment = hasHeaderValue(values.environmentRows);
  if (values.clearEnvironment && hasNewEnvironment) {
    throw new AiMcpValidationError('pages.ai.mcpServer.envConflict');
  }
  return values.clearEnvironment
    ? {}
    : normalizeEnvironmentRows(values.environmentRows);
}

export function buildAiMcpServerPayload(
  values: AiMcpServerFormValues,
): AiMcpServerPayload {
  validateStdio(values);
  const isStdio = values.transportType === 'stdio';
  const payload: AiMcpServerPayload = {
    name: values.name.trim(),
    endpoint: isStdio ? '' : values.endpoint.trim(),
    transportType: values.transportType,
    command: isStdio ? values.command.trim() : null,
    arguments: isStdio ? [...values.arguments] : [],
    environment: isStdio ? resolveFormEnvironment(values) : null,
    description: values.description.trim() || null,
    status: values.status,
    headers: resolveFormHeaders(values),
    clearHeaders: values.clearHeaders,
    // 空数组语义为「全量暴露」，与后端 EnabledToolsJson 一致；明确提交避免 null
    enabledTools: [...values.enabledTools],
  };
  if (values.id !== undefined) {
    payload.id = String(values.id);
  }
  if (values.version != null) {
    payload.version = values.version;
  }
  return payload;
}

export function buildAiMcpProbePayload(
  values: AiMcpServerFormValues,
): AiMcpServerProbePayload {
  validateStdio(values);
  const isStdio = values.transportType === 'stdio';
  return {
    endpoint: isStdio ? '' : values.endpoint.trim(),
    transportType: values.transportType,
    command: isStdio ? values.command.trim() : null,
    arguments: isStdio ? [...values.arguments] : [],
    environment: isStdio ? resolveFormEnvironment(values) : null,
    headers: resolveFormHeaders(values),
  };
}

/** 启停复用修改接口，必须携带当前版本参与乐观锁校验。 */
export function buildAiMcpServerStatusPayload(
  row: Pick<AiMcpServer, 'id' | 'version'>,
  status: AiMcpServerStatus,
): AiMcpServerPayload {
  if (row.version == null || row.version < 1) {
    throw new AiMcpValidationError('pages.ai.mcpServer.versionMissing');
  }
  return { id: String(row.id), status, version: row.version };
}

/** ID 与版本一一对应；版本缺失时拒绝发起删除，避免后端必然拒绝的请求。 */
export function buildAiMcpServerDeletePayload(
  rows: readonly Pick<AiMcpServer, 'id' | 'version'>[],
): AiMcpServerDeletePayload {
  if (rows.length === 0) {
    throw new AiMcpValidationError('pages.ai.mcpServer.deleteNoSelection');
  }
  const ids: string[] = [];
  const versions: number[] = [];
  for (const row of rows) {
    if (row.version == null || row.version < 1) {
      throw new AiMcpValidationError('pages.ai.mcpServer.versionMissing');
    }
    ids.push(String(row.id));
    versions.push(row.version);
  }
  return { ids, versions };
}
