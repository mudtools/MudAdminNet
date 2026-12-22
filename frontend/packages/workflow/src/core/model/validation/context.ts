import type { WorkflowFieldDescriptor } from '../../form-field-descriptor.js';
import type {
  FlowDocument,
  FlowIssue,
  FlowIssueAction,
  FlowIssueAnchor,
} from '../types.js';

import { validateFieldDescriptor } from '../../form-field-descriptor.js';

/** validateDocument 的入参：字段目录与业务路由登记状态。 */
export interface ValidateDocumentOptions {
  /** 已加载的统一字段描述符；业务表单无目录时不传，避免误拒合法变量。 */
  fieldDescriptors?: readonly WorkflowFieldDescriptor[];
  /** 绑定 route 是否已在共享清单登记；仅 BUSINESS 且为 false 时产非阻断 warning。 */
  routeRegistered?: boolean;
}

/** 问题定位信息：stepId/branchId 用于节点与分支层级，field 为字段级定位键。 */
export interface IssuePlacement {
  stepId?: string;
  branchId?: string;
  field?: string;
  anchor?: FlowIssueAnchor;
  action?: FlowIssueAction;
  blocking?: boolean;
}

/**
 * 单次校验会话状态：文档、选项、累计 issues、字段目录缓存与编码占用表。
 * 各阶段校验器只读写本上下文，避免通过闭包共享可变状态。
 */
export class ValidationContext {
  approvalCount = 0;
  readonly descriptorsByPath = new Map<string, WorkflowFieldDescriptor>();
  readonly document: FlowDocument;
  /**
   * 是否提供了就绪的字段目录（缺目录时字段相关校验降级，不误拒）。
   * 三态语义：undefined=未就绪（降级不校验）；[]=就绪且为空（引用字段须报未声明）；非空=就绪。
   */
  readonly hasFieldCatalog: boolean;
  readonly issues: FlowIssue[] = [];
  readonly options: ValidateDocumentOptions;
  readonly usedCodes = new Set<string>();

  constructor(document: FlowDocument, options: ValidateDocumentOptions) {
    this.document = document;
    this.options = options;
    this.hasFieldCatalog = options.fieldDescriptors !== undefined;
  }

  addError(message: string, placement: IssuePlacement = {}): void {
    this.push('error', message, placement);
  }

  addWarning(message: string, placement: IssuePlacement = {}): void {
    this.push('warning', message, placement);
  }

  /** 建立字段路径索引；校验失败或重复路径直接产出 error。 */
  indexFieldDescriptors(): void {
    for (const descriptor of this.options.fieldDescriptors ?? []) {
      const error = validateFieldDescriptor(descriptor);
      if (error) {
        this.addError(`字段描述符错误：${error}`);
        continue;
      }
      if (this.descriptorsByPath.has(descriptor.path)) {
        this.addError(`字段路径重复：${descriptor.path}`);
      } else {
        this.descriptorsByPath.set(descriptor.path, descriptor);
      }
    }
  }

  private push(
    level: FlowIssue['level'],
    message: string,
    placement: IssuePlacement,
  ): void {
    this.issues.push({ level, message, ...placement });
  }
}
