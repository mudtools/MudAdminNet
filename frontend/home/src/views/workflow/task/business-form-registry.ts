import type { BusinessFormRegistry } from '@mud/workflow/core';

import type { Component } from 'vue';

import {
  BUSINESS_FORM_MANIFEST,
  createBusinessFormRegistry,
} from '@mud/workflow/core';
import { LeaveDescription } from '@mud/workflow/views';

/**
 * 业务表单注册表（运行端）。
 *
 * 注册键唯一来源是共享清单 `BUSINESS_FORM_MANIFEST`（注册键 ⊆ 清单，
 * 由 admin/home 两处 register 测试门禁锁定）；请假示例两个路由共用同一组件。
 */
export const businessForms: BusinessFormRegistry<Component> =
  createBusinessFormRegistry<Component>(
    Object.fromEntries(
      BUSINESS_FORM_MANIFEST.map((entry) => [entry.route, LeaveDescription]),
    ),
  );

/** 需要额外校验访问权限的业务页面路由（权限键与注册清单解耦） */
export const ACCESS_GATED_ROUTES: readonly string[] =
  BUSINESS_FORM_MANIFEST.filter(
    (entry) =>
      entry.route === '/workflow/leave' ||
      entry.route.startsWith('/workflow/leave/'),
  ).map((entry) => entry.route);
