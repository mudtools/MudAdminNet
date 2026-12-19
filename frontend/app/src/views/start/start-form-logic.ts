/**
 * 移动端「发起流程」在线表单的纯逻辑层（不依赖任何 UI 运行时，便于单测）。
 *
 * 这里只做四件事：
 * 1. 判定「在线表单 / 业务表单」并给出可解释的中文提示（后端对业务表单直接拒绝）；
 * 2. 生成与复用发起幂等键（同一次填写意图在重试时复用同一键）；
 * 3. 组装提交载荷（`expectedRevision` 只认详情返回的 `startContext.designRevision`）；
 * 4. 提交前的数据整备（剥离隐藏字段 + 公式重算）与失败分类。
 *
 * 表单结构解析、节点构建、联动、校验全部复用 `@/services/start-form`，
 * 本文件不重复实现任何规则语义。
 */

import type {
  StartFormFieldPermission,
  StartFormNode,
} from '@/services/start-form';
import type { FlowFormVo } from '@mud/contracts/workflow';
import type {
  StartableDefinition,
  WorkflowOnlineStartRequest,
} from '@mud/workflow/core';

import { $t as t } from '@/locales';
import {
  applyStartFormFormulas,
  evaluateLinkage,
  readPath,
  stripHiddenFields,
} from '@/services/start-form';
import { errorMessage } from '@/utils/errors';
import { BusinessException, UnauthorizedException } from '@mud/contracts/http';
import {
  getWorkflowTaskErrorCode,
  WORKFLOW_REVISION_CONFLICT,
} from '@mud/workflow/core';

/** 发起幂等键前缀（与任务办理的 `mud-workflow:` 家族保持同一命名空间）。 */
export const START_IDEMPOTENCY_PREFIX = 'mud-workflow:start';

/** 服务端幂等键长度上限，超出会被拒绝。 */
const MAX_IDEMPOTENCY_KEY_LENGTH = 128;

/** 表单类型：0=内置（在线）表单，1=业务表单。 */
const ONLINE_FORM_TYPE = 0;

/** 在线表单定义：只有内置表单能在端内填写。 */
export function isOnlineFormDefinition(
  item: Pick<StartableDefinition, 'formType'>,
): boolean {
  return Number(item.formType) === ONLINE_FORM_TYPE;
}

/** 业务表单提示：带上流程名，便于用户确认点错了哪一条。 */
export function describeBusinessForm(
  item: Pick<StartableDefinition, 'flowName'>,
): string {
  const name = (item.flowName ?? '').trim();
  return name
    ? t('pages.app.start.businessHintWithName', { name })
    : t('pages.app.start.businessHint');
}

/**
 * 后端拒绝业务表单时的文案特征。
 *
 * 服务端在不同入口用了不同措辞，注意「未绑定在线表单」那一条并不含「业务表单」四个字：
 * - 详情：`该流程绑定业务表单` / `流程绑定的是业务表单`
 * - 发起：`该流程绑定的是业务表单，请使用业务页面发起`
 * - 发起：`该流程未绑定在线表单，请使用业务页面发起`
 * - 表单准备：`业务表单不支持在线发起`
 */
// i18n-ignore 匹配后端业务表单拒绝文案的中文特征
const BUSINESS_FORM_REJECTION_PATTERNS = [
  /业务表单/,
  /未绑定在线表单/,
  /业务页面发起/,
];

export function isBusinessFormRejection(error: unknown): boolean {
  const message = error instanceof Error ? error.message : String(error ?? '');
  return BUSINESS_FORM_REJECTION_PATTERNS.some((pattern) =>
    pattern.test(message),
  );
}

function defaultAttemptId(): string {
  if (globalThis.crypto?.randomUUID) return globalThis.crypto.randomUUID();
  return `${Date.now().toString(36)}-${Math.random().toString(36).slice(2)}`;
}

/** 生成一次发起意图的随机部分；测试可注入确定性实现。 */
export function createStartAttemptId(
  random: () => string = defaultAttemptId,
): string {
  return random();
}

/**
 * 发起幂等键：同一 definitionId + 同一 attemptId 必须产出同一键，
 * 这样「网络抖动后重试」不会在服务端被当成第二次发起。
 */
export function createStartIdempotencyKey(
  definitionId: string,
  attemptId: string,
): string {
  const id = String(definitionId).trim();
  const attempt = attemptId.trim();
  if (!id || !attempt) {
    throw new Error(t('pages.app.start.errors.idempotencyRequired'));
  }
  const key = `${START_IDEMPOTENCY_PREFIX}:${id}:${attempt}`;
  if (key.length > MAX_IDEMPOTENCY_KEY_LENGTH) {
    throw new Error(t('pages.app.start.errors.idempotencyTooLong'));
  }
  return key;
}

/**
 * 提交必须使用详情返回的修订号：列表里的 `designRevision` 可能与详情表单内容不同源，
 * 缺失时返回空串，由调用方拒绝提交而不是回退到列表值。
 */
export function resolveExpectedRevision(form?: FlowFormVo | null): string {
  return (form?.startContext?.designRevision ?? '').trim();
}

/** 组装 `POST /workflow/form/start` 的入参（字段名与 `OnlineFormStartBo` 一一对应）。 */
export function buildStartPayload(input: {
  businessTitle?: string;
  definitionId: string;
  expectedRevision: string;
  formData: Record<string, unknown>;
}): WorkflowOnlineStartRequest {
  const title = (input.businessTitle ?? '').trim();
  return {
    definitionId: String(input.definitionId),
    expectedRevision: input.expectedRevision,
    formData: input.formData,
    ...(title ? { businessTitle: title } : {}),
  };
}

/** 表单值快照：把响应式代理拍成普通对象，避免提交时带上 Vue 内部字段。 */
function snapshotFormData(data: Record<string, unknown>) {
  return JSON.parse(JSON.stringify(data)) as Record<string, unknown>;
}

/**
 * 提交前的数据整备：剥离字段权限为 hidden 的字段，再按表单公式重算一次。
 * 服务端发起时会按同一口径再处理一遍，这里只是让用户看到的与提交的保持一致。
 */
export function buildSubmitFormData(input: {
  data: Record<string, unknown>;
  permissions?: Record<string, StartFormFieldPermission | string>;
  rule: unknown[];
}): Record<string, unknown> {
  const stripped = stripHiddenFields(
    snapshotFormData(input.data),
    input.permissions,
  );
  const { changed, values } = applyStartFormFormulas(input.rule, stripped);
  return changed ? { ...stripped, ...values } : stripped;
}

/**
 * 收集「可见且必填、但移动端渲染不了」的字段标题。
 *
 * 与 `validateStartForm` 同口径（跳过字段权限隐藏与联动隐藏），但**不**跳过
 * unsupported：这类字段一旦必填，提交必然被服务端拒绝，必须提前拦下并说明原因。
 */
export function collectUnsupportedRequiredFields(
  nodes: StartFormNode[],
  scopeData: unknown,
): string[] {
  const result: string[] = [];
  const linkage = evaluateLinkage(nodes, scopeData);
  for (const node of nodes) {
    if (node.kind === 'display' || !node.field) continue;
    if (node.kind === 'container') {
      result.push(
        ...collectUnsupportedRequiredFields(
          node.children ?? [],
          readPath(scopeData, node.field),
        ),
      );
      continue;
    }
    if (node.kind === 'rows') {
      const rows = readPath(scopeData, node.field);
      if (!Array.isArray(rows)) continue;
      for (const row of rows) {
        result.push(
          ...collectUnsupportedRequiredFields(node.children ?? [], row),
        );
      }
      continue;
    }
    if (node.hidden || linkage[node.field]?.hidden) continue;
    if (node.control !== 'unsupported') continue;
    if (node.required || linkage[node.field]?.required === true) {
      result.push(
        t('pages.app.start.unsupported.item', {
          reason:
            node.unsupportedReason ?? t('pages.app.start.unsupported.fallback'),
          title: node.title,
        }),
      );
    }
  }
  return result;
}

/** 取第一条校验错误用于顶部提示。 */
export function firstFormError(errors: Record<string, string>): string {
  const [first] = Object.values(errors);
  return first ?? '';
}

/** 提交失败的三种处理口径：权限收回、修订冲突、其他。 */
export type StartFailureKind = 'access' | 'other' | 'revision';

export function classifyStartFailure(error: unknown): StartFailureKind {
  if (getWorkflowTaskErrorCode(error) === WORKFLOW_REVISION_CONFLICT) {
    return 'revision';
  }
  if (error instanceof UnauthorizedException) return 'access';
  if (error instanceof BusinessException) {
    return error.code === 401 || error.code === 403 ? 'access' : 'other';
  }
  return 'other';
}

/**
 * 失败文案：业务异常透出服务端中文文案，其余统一走端内 `errorMessage`
 * （离线 / 超时 / 未知异常各有可读中文，不把英文技术信息甩给用户）。
 */
export function startFailureMessage(
  error: unknown,
  kind: StartFailureKind = classifyStartFailure(error),
): string {
  if (kind === 'revision') {
    return t('pages.app.start.failure.revision');
  }
  if (kind === 'access') {
    return t('pages.app.start.failure.access');
  }
  if (
    error instanceof BusinessException ||
    error instanceof UnauthorizedException
  ) {
    return error.message || t('pages.app.start.failure.default');
  }
  return errorMessage(error);
}
