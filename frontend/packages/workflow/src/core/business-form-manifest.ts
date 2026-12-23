/**
 * 业务表单路由共享清单（单一注册源）。
 *
 * home 与 admin 的业务表单注册表键必须来自本清单（测试门禁锁定），
 * 管理端据此提供 route 联想与「未登记」预警；运行端注册见各端 register。
 */
import type {
  WorkflowBusinessFormDescriptor,
  WorkflowBusinessFormFieldDescriptor,
} from '@mud/contracts/workflow';

import { normalizeBusinessFormPath } from './business-form.js';

/** 清单中的字段声明，代表业务页面真实实现的字段（业务系统实施负责同步）。 */
export interface BusinessFormManifestField {
  /** 字段名（与 formData 路径末段一致） */
  field: string;
  /** 控件类型（form-create 控件名，用于描述符类型对账） */
  controlType: string;
  /** 值类型（number/string/date/datetime/...），省略时只做存在性对账 */
  valueType?: string;
}

export interface BusinessFormManifestEntry {
  /** 业务页面真实路由（规范化后的绝对路径） */
  route: string;
  /** 标题 i18n 键 */
  titleKey: string;
  /** 说明 i18n 键 */
  descriptionKey: string;
  /** 页面真实字段清单；省略表示该 route 不做字段对账（如仅入口页） */
  fields?: readonly BusinessFormManifestField[];
}

export type BusinessDescriptorDriftKind =
  /** 描述符声明了页面不存在的字段 */
  | 'descriptor-only'
  /** 页面有但描述符缺失 */
  | 'page-only'
  /** 同一字段的控件/值类型不一致 */
  | 'type-mismatch';

export interface BusinessDescriptorDrift {
  field: string;
  kind: BusinessDescriptorDriftKind;
  descriptorControlType?: string;
  pageControlType?: string;
}

export interface BusinessDescriptorDiff {
  drifts: BusinessDescriptorDrift[];
  /** 清单未登记或无字段声明时为 false，此时不产出漂移项 */
  comparable: boolean;
  routeFound: boolean;
}

function descriptorFields(
  descriptor: null | undefined | WorkflowBusinessFormDescriptor,
): WorkflowBusinessFormFieldDescriptor[] {
  if (!descriptor || !Array.isArray(descriptor.fields)) return [];
  return descriptor.fields.filter(
    (field): field is WorkflowBusinessFormFieldDescriptor =>
      !!field && typeof field.field === 'string',
  );
}

/**
 * 描述符 vs 清单字段的开发期对账（纯函数、只读）。
 * 未登记 route 或清单未声明 fields 时 comparable=false，由调用方提示补登记而非误报。
 */
export function diffBusinessDescriptor(
  route: unknown,
  descriptor?: null | WorkflowBusinessFormDescriptor,
): BusinessDescriptorDiff {
  const entry = findBusinessFormManifest(route);
  const pageFields = entry?.fields ?? [];
  if (!entry || pageFields.length === 0) {
    return { comparable: false, drifts: [], routeFound: Boolean(entry) };
  }
  const byPage = new Map(pageFields.map((item) => [item.field, item]));
  const byDescriptor = new Map(
    descriptorFields(descriptor).map((item) => [item.field, item]),
  );
  const fields = new Set([...byPage.keys(), ...byDescriptor.keys()]);
  const drifts: BusinessDescriptorDrift[] = [];
  for (const field of [...fields].sort()) {
    const page = byPage.get(field);
    const declared = byDescriptor.get(field);
    if (declared && !page) {
      drifts.push({
        field,
        kind: 'descriptor-only',
        descriptorControlType: declared.controlType,
      });
      continue;
    }
    if (page && !declared) {
      drifts.push({
        field,
        kind: 'page-only',
        pageControlType: page.controlType,
      });
      continue;
    }
    if (
      page &&
      declared &&
      (declared.controlType !== page.controlType ||
        (page.valueType !== undefined &&
          declared.valueType !== undefined &&
          declared.valueType !== page.valueType))
    ) {
      drifts.push({
        descriptorControlType: declared.controlType,
        field,
        kind: 'type-mismatch',
        pageControlType: page.controlType,
      });
    }
  }
  return { comparable: true, drifts, routeFound: true };
}

/** 请假业务详情/编辑路由，登记用于任务详情只读描述对账。 */
export const LEAVE_FORM_ROUTE = '/workflow/leave';
/** 请假业务发起路由，供发起中心抽屉复用业务表单视图。 */
export const LEAVE_START_FORM_ROUTE = '/workflow/leave/start';

export const BUSINESS_FORM_MANIFEST: readonly BusinessFormManifestEntry[] = [
  {
    route: LEAVE_FORM_ROUTE,
    titleKey: 'pages.workflow.mimic.businessForms.leave.title',
    descriptionKey: 'pages.workflow.mimic.businessForms.leave.description',
    // 与 LeaveForm.vue 实际字段、后端 WorkflowDemoFormDescriptor 种子保持一致。
    fields: [
      { controlType: 'select', field: 'leaveType' },
      { controlType: 'datePicker', field: 'startDate', valueType: 'date' },
      { controlType: 'datePicker', field: 'endDate', valueType: 'date' },
      { controlType: 'inputNumber', field: 'leaveDays', valueType: 'number' },
      { controlType: 'textarea', field: 'remark' },
    ],
  },
  {
    route: LEAVE_START_FORM_ROUTE,
    titleKey: 'pages.workflow.mimic.businessForms.leaveStart.title',
    descriptionKey: 'pages.workflow.mimic.businessForms.leaveStart.description',
  },
];

const ENTRIES_BY_ROUTE = new Map<null | string, BusinessFormManifestEntry>(
  BUSINESS_FORM_MANIFEST.map((entry) => [
    normalizeBusinessFormPath(entry.route),
    entry,
  ]),
);

/**
 * 按归一化路由查询清单；未登记（含非法路径）返回 undefined，
 * 由调用方产出「运行时无法进入」的非阻断 warning。
 */
export function findBusinessFormManifest(
  route: unknown,
): BusinessFormManifestEntry | undefined {
  if (typeof route !== 'string') return undefined;
  const normalized = normalizeBusinessFormPath(route);
  if (!normalized) return undefined;
  return ENTRIES_BY_ROUTE.get(normalized);
}
