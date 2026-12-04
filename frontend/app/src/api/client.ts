import type {
  CaptchaResponse,
  MessageCategory,
  MobileMessage,
  MobileMessagePage,
  MobileTaskActionResult,
  MobileTaskDecision,
  MobileTaskDetailPayload,
  MobileTaskTransfer,
  MudId,
  OnlineDevice,
  PageQuery,
  PageResult,
  PushTokenPayload,
  TaskKind,
  WorkflowTaskRecord,
} from '@/types/mobile';
import type { RouteMenu } from '@mud/contracts';
import type { ApplicationRuntime } from '@mud/core';
import type { BasicUserInfo } from '@mud/foundation';
import type { StartableDefinition } from '@mud/workflow/core';

import { APP_CLIENT_ID, APP_VERSION } from '@/config';
import { BusinessException } from '@mud/contracts/http';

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
  messageId: number | string;
  path?: null | string;
  title?: null | string;
  type?: null | string;
}

export interface MessageBoxResponse {
  hasMore: boolean;
  list: RawMobileMessage[];
  unreadCount: number | string;
}

export interface UserInfoResponse {
  permissions: string[];
  roles: string[];
  user: {
    avatar?: string;
    avatarUrl?: string;
    deptName?: string;
    email?: string;
    nickName?: string;
    phoneNumber?: string;
    userId: MudId;
    userName: string;
  };
}

export interface AppUser extends BasicUserInfo {
  deptName?: string;
  phoneNumber?: string;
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
    title: raw.title || message || '系统消息',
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
        throw new Error('登录响应缺少访问令牌。');
      }
      if (result.client_id && result.client_id !== APP_CLIENT_ID) {
        throw new BusinessException(403, '当前账号无权访问移动端。');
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

export type { MobileTaskActionResult };
