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
  description: string;
  status: AiMcpServerStatus;
  version?: null | number;
  /** 仅用于展示已有请求头名称，不承载任何明文。 */
  existingHeaderNames: string[];
  headerRows: AiMcpHeaderRow[];
  clearHeaders: boolean;
}

export const MCP_STATUS_OPTIONS: { label: string; value: AiMcpServerStatus }[] =
  [
    { label: '启用', value: '0' },
    { label: '停用', value: '1' },
  ];

export const MAX_MCP_HEADERS = 30;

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
    description: '',
    status: '0',
    existingHeaderNames: [],
    headerRows: [],
    clearHeaders: false,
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
    description: record.description ?? '',
    status: record.status,
    version: record.version,
    // 读模型没有请求头明文，编辑时必须从空输入行开始。
    existingHeaderNames: [...record.headerNames],
  };
}

export function validateAiMcpEndpoint(value: string): string | undefined {
  const endpoint = value.trim();
  if (!endpoint) {
    return '请输入 MCP 服务端点';
  }
  if (endpoint.length > 500) {
    return 'MCP 服务端点不能超过 500 个字符';
  }
  try {
    const url = new URL(endpoint);
    if (url.protocol !== 'http:' && url.protocol !== 'https:') {
      return 'MCP 服务端点必须使用 http 或 https 协议';
    }
  } catch {
    return '请输入合法的 http(s) 绝对地址';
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
      throw new Error('请求头名称不能为空');
    }
    if (name.length > 1000) {
      throw new Error('请求头名称不能超过 1000 个字符');
    }
    if (!HEADER_NAME_PATTERN.test(name)) {
      throw new Error('请求头名称包含非法字符');
    }
    if (seenNames.has(name.toLowerCase())) {
      throw new Error('请求头名称不能重复');
    }
    if (value.length > 1000) {
      throw new Error(`请求头 ${name} 的值不能超过 1000 个字符`);
    }
    if (hasInvalidHeaderValueControlCharacter(value)) {
      throw new Error(`请求头 ${name} 的值包含非法控制字符`);
    }

    seenNames.add(name.toLowerCase());
    entries.push([name, value]);
  }

  if (entries.length > MAX_MCP_HEADERS) {
    throw new Error(`MCP 请求头不能超过 ${MAX_MCP_HEADERS} 项`);
  }
  return entries.length > 0 ? Object.fromEntries(entries) : null;
}

function resolveFormHeaders(values: AiMcpServerFormValues) {
  const hasNewHeaders = hasHeaderValue(values.headerRows);
  if (values.clearHeaders && hasNewHeaders) {
    throw new Error('清空请求头与填写新请求头不能同时进行');
  }
  return values.clearHeaders
    ? null
    : normalizeAiMcpHeaderRows(values.headerRows);
}

export function buildAiMcpServerPayload(
  values: AiMcpServerFormValues,
): AiMcpServerPayload {
  const payload: AiMcpServerPayload = {
    name: values.name.trim(),
    endpoint: values.endpoint.trim(),
    description: values.description.trim() || null,
    status: values.status,
    headers: resolveFormHeaders(values),
    clearHeaders: values.clearHeaders,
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
  return {
    endpoint: values.endpoint.trim(),
    headers: resolveFormHeaders(values),
  };
}

/** 启停复用修改接口，必须携带当前版本参与乐观锁校验。 */
export function buildAiMcpServerStatusPayload(
  row: Pick<AiMcpServer, 'id' | 'version'>,
  status: AiMcpServerStatus,
): AiMcpServerPayload {
  if (row.version == null || row.version < 1) {
    throw new Error('MCP 服务数据版本缺失，请刷新后重试');
  }
  return { id: String(row.id), status, version: row.version };
}

/** ID 与版本一一对应；版本缺失时拒绝发起删除，避免后端必然拒绝的请求。 */
export function buildAiMcpServerDeletePayload(
  rows: readonly Pick<AiMcpServer, 'id' | 'version'>[],
): AiMcpServerDeletePayload {
  if (rows.length === 0) {
    throw new Error('请至少选择一条 MCP 服务记录');
  }
  const ids: string[] = [];
  const versions: number[] = [];
  for (const row of rows) {
    if (row.version == null || row.version < 1) {
      throw new Error('MCP 服务数据版本缺失，请刷新后重试');
    }
    ids.push(String(row.id));
    versions.push(row.version);
  }
  return { ids, versions };
}
