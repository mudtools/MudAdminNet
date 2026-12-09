/**
 * 业务表单路由共享清单（单一注册源）。
 *
 * home 与 admin 的业务表单注册表键必须来自本清单（测试门禁锁定），
 * 管理端据此提供 route 联想与「未登记」预警；运行端注册见各端 register。
 */
import { normalizeBusinessFormPath } from './business-form.js';

export interface BusinessFormManifestEntry {
  /** 业务页面真实路由（规范化后的绝对路径） */
  route: string;
  /** 标题 i18n 键 */
  titleKey: string;
  /** 说明 i18n 键 */
  descriptionKey: string;
}

export const BUSINESS_FORM_MANIFEST: readonly BusinessFormManifestEntry[] = [
  {
    route: '/workflow/leave',
    titleKey: 'pages.workflow.mimic.businessForms.leave.title',
    descriptionKey: 'pages.workflow.mimic.businessForms.leave.description',
  },
  {
    route: '/workflow/leave/start',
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
