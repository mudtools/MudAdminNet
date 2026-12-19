import type {
  CaptchaResponse,
  MessageCategory,
  MobileMessage,
  MobileMessagePage,
  MobileTaskActionResult,
  MobileTaskClaim,
  MobileTaskDecision,
  MobileTaskDetailPayload,
  MobileTaskSignature,
  MobileTaskTransfer,
  OnlineDevice,
  PushTokenPayload,
  TaskKind,
  WorkflowTaskRecord,
} from '@/types/mobile';
import type {
  DictData,
  ID,
  PageQuery,
  PageResult,
  RouteMenu,
  UserInfoResponse,
} from '@mud/contracts';
import type { FlowFormVo } from '@mud/contracts/workflow';
import type { ApplicationRuntime } from '@mud/core';
import type { BasicUserInfo } from '@mud/foundation';
import type {
  StartableDefinition,
  WorkflowDictOption,
  WorkflowHandlerGroup,
  WorkflowHandlerInfo,
  WorkflowHandlerPage,
  WorkflowHandlerQuery,
  WorkflowOnlineStartRequest,
  WorkflowOnlineStartResult,
  WorkflowRemoteOptionItem,
  WorkflowRemoteOptionSource,
} from '@mud/workflow/core';

import { APP_CLIENT_ID, APP_VERSION } from '@/config';
import { $t as t } from '@/locales';
import { BusinessException, ContentTypeEnum } from '@mud/contracts/http';

export interface LoginParams {
  code?: string;
  password: string;
  username: string;
  uuid?: string;
}

export interface LoginResult {
  access_token: string;
  client_id: string;
  expire_in: number;
  refresh_expire_in: number;
  refresh_token: string;
}

export interface RawMobileMessage {
  category?: string;
  content?: null | string;
  createTime?: null | string;
  isRead?: boolean;
  message?: null | string;
  messageId: ID;
  path?: null | string;
  title?: null | string;
  type?: null | string;
}

export interface MessageBoxResponse {
  hasMore: boolean;
  list: RawMobileMessage[];
  unreadCount: number | string;
}

export interface AppUser extends BasicUserInfo {
  deptName?: string;
  phoneNumber?: string;
}

/** 在线表单附件引用：提交时服务端按 ossId 校验存在性与本人上传归属。 */
export interface FormAttachment {
  name: string;
  ossId: string;
  url?: string;
}

interface RawOssUpload {
  fileName?: null | string;
  ossId?: null | string;
  url?: null | string;
}

interface RawHandlerRow {
  groupName?: null | string;
  handlerCode?: null | string;
  handlerName?: null | string;
  storageId?: null | string;
}

interface RawHandlerTreeNode {
  children?: RawHandlerTreeNode[];
  id?: ID | null;
  name?: null | string;
}

interface RawHandlerPage {
  handlerAuths?: { rows?: RawHandlerRow[]; total?: number };
  treeSelections?: RawHandlerTreeNode[];
}

/** 后端 TreeVo（id/name/children）转办理人分组节点。 */
function toHandlerGroup(node: RawHandlerTreeNode): WorkflowHandlerGroup {
  return {
    children:
      node.children && node.children.length > 0
        ? node.children.map(toHandlerGroup)
        : undefined,
    key: String(node.id ?? ''),
    label: node.name ?? String(node.id ?? ''),
  };
}

interface RawStartResult {
  processInstanceId?: ID | null;
  taskId?: ID | null;
}

const taskEndpoints: Record<TaskKind, string> = {
  copy: '/workflow/task/pageByTaskCopy',
  done: '/workflow/task/pageByTaskFinish',
  wait: '/workflow/task/pageByTaskWait',
};

const messageCategories = new Set<MessageCategory>([
  'notice',
  'system',
  'workflow',
]);

export function mapMobileMessage(raw: RawMobileMessage): MobileMessage {
  const message = raw.message ?? raw.content ?? '';
  const category = messageCategories.has(raw.category as MessageCategory)
    ? (raw.category as MessageCategory)
    : 'notice';
  return {
    category,
    content: raw.content ?? message,
    createTime: raw.createTime ?? '',
    isRead: Boolean(raw.isRead),
    message,
    messageId: String(raw.messageId),
    path: raw.path,
    title: raw.title || message || t('pages.app.errors.systemMessage'),
    type: raw.type ?? 'notice',
  };
}

export function mapUserInfo(response: UserInfoResponse): AppUser {
  return {
    avatar: response.user.avatar || '',
    avatarUrl: response.user.avatarUrl || '',
    deptName: response.user.deptName,
    email: response.user.email || '',
    permissions: response.permissions ?? [],
    phoneNumber: response.user.phoneNumber,
    realName: response.user.nickName || response.user.userName,
    roles: response.roles ?? [],
    userId: response.user.userId,
    username: response.user.userName,
  };
}

export function createMobileApi(client: ApplicationRuntime['http']) {
  return {
    async captcha() {
      return client.get<CaptchaResponse>('/auth/code', {
        errorMessageMode: 'none',
        skipUnauthorizedHandler: true,
        withToken: false,
      });
    },
    async devices() {
      return client.get<PageResult<OnlineDevice>>('/monitor/online');
    },
    async getInfo() {
      return client.get<null | UserInfoResponse>('/system/user/getInfo');
    },
    async login(params: LoginParams, deviceId: string) {
      const result = await client.post<LoginResult>(
        '/auth/login',
        {
          clientId: APP_CLIENT_ID,
          clientVersion: APP_VERSION,
          deviceId,
          deviceType: 'app',
          ...(params.code ? { code: params.code } : {}),
          ...(params.uuid ? { uuid: params.uuid } : {}),
          grantType: 'password',
          password: params.password,
          username: params.username,
        },
        {
          encrypt: true,
          errorMessageMode: 'none',
          skipUnauthorizedHandler: true,
          withToken: false,
        },
      );
      if (!result?.access_token) {
        throw new Error(t('pages.app.errors.missingAccessToken'));
      }
      if (result.client_id && result.client_id !== APP_CLIENT_ID) {
        throw new BusinessException(
          403,
          t('pages.app.errors.mobileAccessForbidden'),
        );
      }
      return result;
    },
    async logout() {
      return client.post<void>('/auth/logout', undefined, {
        errorMessageMode: 'none',
        skipUnauthorizedHandler: true,
      });
    },
    async refreshToken(refreshToken: string) {
      // 服务端 refresh token 为一次性使用（轮换），调用方必须立刻落盘新令牌
      return client.post<LoginResult>(
        '/auth/refresh',
        { clientVersion: APP_VERSION, refresh_token: refreshToken },
        {
          errorMessageMode: 'none',
          skipUnauthorizedHandler: true,
          withToken: false,
        },
      );
    },
    async markMessageRead(messageId: string) {
      return client.put<boolean>(
        `/resource/message/read/${encodeURIComponent(messageId)}`,
        undefined,
        {
          errorMessageMode: 'none',
        },
      );
    },
    /**
     * 批量消息已读（服务端上限 100 条、重复调用幂等）。
     * 雪花 ID 以字符串提交，服务端 LongToStringConverter 兼容字符串入参。
     */
    async markMessagesRead(messageIds: string[]) {
      if (messageIds.length === 0) return 0;
      return client.post<number>(
        '/resource/message/read/batch',
        { messageIds },
        {
          errorMessageMode: 'none',
        },
      );
    },
    async markTaskRead(taskId: string) {
      return client.post<boolean>(
        `/workflow/task/ccRead/${encodeURIComponent(taskId)}`,
      );
    },
    async messages(
      query: PageQuery & { category?: MessageCategory },
    ): Promise<MobileMessagePage> {
      const page = await client.get<MessageBoxResponse>(
        '/resource/message/box',
        {
          params: query,
        },
      );
      return {
        hasMore: Boolean(page.hasMore),
        items: (page.list ?? []).map(mapMobileMessage),
        unreadCount: Number(page.unreadCount ?? 0),
      };
    },
    async mobileTask(taskId: string) {
      return client.get<MobileTaskDetailPayload>(
        `/workflow/task/mobile/${encodeURIComponent(taskId)}`,
      );
    },
    async registerPushToken(payload: PushTokenPayload) {
      await client.put<void>('/monitor/online/myself/push-token', payload, {
        errorMessageMode: 'none',
      });
    },
    async revokeDevice(tokenId: string) {
      return client.delete<void>(
        `/monitor/online/myself/${encodeURIComponent(tokenId)}`,
        undefined,
        {
          errorMessageMode: 'none',
        },
      );
    },
    /**
     * 本端授权路由（deviceType=app 由服务端按菜单 Mobile 标记剪枝）。
     * 只用于首页入口目录与深链许可判断，不注册动态路由。
     */
    async routers() {
      return client.get<RouteMenu[]>('/system/menu/getRouters');
    },
    async listStartable() {
      const rows = await client.get<StartableDefinition[]>(
        '/workflow/form/startable',
      );
      return rows.map((row) => ({
        ...row,
        definitionId: String(row.definitionId),
        formId: row.formId == null ? row.formId : String(row.formId),
      }));
    },
    /**
     * 读取某个可发起流程的表单定义（在线表单返回 formContent + startContext）。
     * 业务表单（formType=1）后端直接拒绝，由调用方给出可解释提示。
     */
    async startableForm(definitionId: string) {
      return client.get<FlowFormVo>(
        `/workflow/form/startable/${encodeURIComponent(definitionId)}`,
      );
    },
    /** 在线表单发起；expectedRevision 必须取详情 startContext.designRevision。 */
    async startOnlineForm(
      payload: WorkflowOnlineStartRequest,
      meta: { idempotencyKey?: string } = {},
    ): Promise<WorkflowOnlineStartResult> {
      const result = await client.post<RawStartResult>(
        '/workflow/form/start',
        { ...payload, definitionId: String(payload.definitionId) },
        {
          errorMessageMode: 'none',
          ...(meta.idempotencyKey
            ? { idempotencyKey: meta.idempotencyKey }
            : {}),
        },
      );
      if (
        result?.processInstanceId === undefined ||
        result.processInstanceId === null
      ) {
        throw new Error(t('pages.app.errors.missingInstanceId'));
      }
      return {
        instanceId: String(result.processInstanceId),
        ...(result.taskId === undefined || result.taskId === null
          ? {}
          : { taskId: String(result.taskId) }),
      };
    },
    /** 字典选项（登录即可读，工作流表单与业务端表单共用）。 */
    async formDictOptions(dictType: string) {
      const rows = await client.get<DictData[]>(
        `/system/dict/data/type/${encodeURIComponent(dictType)}`,
        { errorMessageMode: 'none' },
      );
      return rows.map((row): WorkflowDictOption => ({
        label: row.dictLabel,
        value: row.dictValue,
      }));
    },
    /** 已登记的表单远程数据源键（前端只持有登记键，真实地址留在服务端）。 */
    async formOptionSources() {
      return client.get<WorkflowRemoteOptionSource[]>(
        '/workflow/form/options',
        {
          errorMessageMode: 'none',
        },
      );
    },
    async formRemoteOptions(sourceKey: string) {
      return client.get<WorkflowRemoteOptionItem[]>(
        `/workflow/form/options/${encodeURIComponent(sourceKey)}`,
        { errorMessageMode: 'none' },
      );
    },
    /** 人员/部门办理人检索（与办理页共用同一端点），分页与部门树一次返回。 */
    async formHandlerOptions(
      query: WorkflowHandlerQuery,
    ): Promise<WorkflowHandlerPage> {
      const result = await client.get<RawHandlerPage>(
        '/workflow/designer/handler-result',
        { errorMessageMode: 'none', params: query },
      );
      return {
        groups: (result?.treeSelections ?? []).map(toHandlerGroup),
        rows: (result?.handlerAuths?.rows ?? [])
          .filter((row): row is RawHandlerRow & { storageId: string } =>
            Boolean(row.storageId),
          )
          .map((row): WorkflowHandlerInfo => ({
            storageId: String(row.storageId),
            groupName: row.groupName ?? undefined,
            handlerCode: row.handlerCode ?? undefined,
            handlerName: row.handlerName ?? null,
          })),
        total: result?.handlerAuths?.total ?? 0,
      };
    },
    /** 已选办理人名称回显（选项页未命中时补名称）。 */
    async formHandlerFeedback(storageIds: string[]) {
      if (storageIds.length === 0) return [];
      const rows = await client.get<RawHandlerRow[]>(
        '/workflow/designer/handler-feedback',
        { errorMessageMode: 'none', params: { storageIds } },
      );
      return (rows ?? [])
        .filter((row): row is RawHandlerRow & { storageId: string } =>
          Boolean(row.storageId),
        )
        .map((row): WorkflowHandlerInfo => ({
          storageId: String(row.storageId),
          handlerName: row.handlerName ?? null,
        }));
    },
    /** 在线表单附件上传：文件落 sys_oss，表单值只保存 { ossId, name, url }。 */
    async formUpload(file: File): Promise<FormAttachment> {
      const body = new FormData();
      body.append('file', file);
      const result = await client.post<RawOssUpload>(
        '/workflow/form/upload',
        body,
        {
          errorMessageMode: 'none',
          headers: { 'Content-Type': ContentTypeEnum.FORM_DATA },
          timeout: 60_000,
        },
      );
      if (!result?.ossId) {
        throw new Error(
          t('pages.app.errors.missingUploadFileId', { name: file.name }),
        );
      }
      return {
        name: result.fileName || file.name,
        ossId: String(result.ossId),
        ...(result.url ? { url: result.url } : {}),
      };
    },
    async tasks(kind: TaskKind, query: PageQuery) {
      return client.get<PageResult<WorkflowTaskRecord>>(taskEndpoints[kind], {
        params: query,
      });
    },
    async unregisterPushToken(payload: PushTokenPayload) {
      await client.delete<void>('/monitor/online/myself/push-token', payload, {
        errorMessageMode: 'none',
        // 过期清理路径上令牌可能刚失效：解绑失败不能反过来打断本地会话清理。
        skipUnauthorizedHandler: true,
      });
    },
    async unreadMessages() {
      const categories: MessageCategory[] = ['notice', 'system', 'workflow'];
      const pages = await Promise.all(
        categories.map((category) =>
          client.get<MessageBoxResponse>('/resource/message/box', {
            params: { category, pageNum: 1, pageSize: 1 },
          }),
        ),
      );
      return pages.reduce(
        (total, page) => total + Number(page.unreadCount ?? 0),
        0,
      );
    },
  };
}

export type MobileApi = ReturnType<typeof createMobileApi>;

export async function completeMobileTask(
  client: ApplicationRuntime['http'],
  input: MobileTaskDecision,
): Promise<void> {
  const skipType = input.action === 'approve' ? 'PASS' : 'REJECT';
  const writeOptions = {
    expectedVersion: input.expectedVersion,
    idempotencyKey: input.idempotencyKey,
  };

  // Y 表示库内在线表单；只读办理必须沿用服务端实例数据，不能改走业务表单接口。
  if (input.formCustom?.trim().toUpperCase() === 'Y') {
    return client.post<void>(
      '/workflow/designer/execute/handle',
      { preserveFormData: true },
      {
        ...writeOptions,
        params: {
          message: input.message ?? '',
          skipType,
          taskId: input.taskId,
        },
      },
    );
  }

  return client.post<void>(
    '/workflow/task/completeTask',
    {
      message: input.message,
      skipType,
      taskId: input.taskId,
    },
    writeOptions,
  );
}

export async function transferMobileTask(
  client: ApplicationRuntime['http'],
  input: MobileTaskTransfer,
): Promise<void> {
  return client.post<void>(
    '/workflow/task/taskOperation/transferTask',
    {
      message: input.message,
      taskId: input.taskId,
      userId: input.targetUserId,
    },
    {
      expectedVersion: input.expectedVersion,
      idempotencyKey: input.idempotencyKey,
    },
  );
}

/** 认领候选任务：节点无人可审兜底为 candidate 且任务尚无办理人时服务端才下发该动作。 */
export async function claimMobileTask(
  client: ApplicationRuntime['http'],
  input: MobileTaskClaim,
): Promise<void> {
  return client.post<void>(
    `/workflow/task/claimTask/${encodeURIComponent(input.taskId)}`,
    undefined,
    {
      expectedVersion: input.expectedVersion,
      idempotencyKey: input.idempotencyKey,
    },
  );
}

/** 加签/减签：目标为多选，服务端要求减签后至少保留一位办理人。 */
export async function signatureMobileTask(
  client: ApplicationRuntime['http'],
  input: MobileTaskSignature,
): Promise<void> {
  return client.post<void>(
    `/workflow/task/taskOperation/${input.operation}`,
    {
      message: input.message,
      taskId: input.taskId,
      userIds: input.targetUserIds,
    },
    {
      expectedVersion: input.expectedVersion,
      idempotencyKey: input.idempotencyKey,
    },
  );
}

export type { MobileTaskActionResult };
