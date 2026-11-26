import type {
  DeviceDescriptor,
  MobileMessage,
  MobileMessagePage,
  MobileTaskActionResult,
  MobileTaskDecision,
  MobileTaskDetailPayload,
  MobileTaskTransfer,
  MudId,
  PageQuery,
  PageResult,
  TaskKind,
  UserDevice,
  WorkflowTaskRecord,
} from '@/types/mobile';
import type { ApplicationRuntime } from '@mud/core';
import type { BasicUserInfo } from '@mud/foundation';

import { APP_CLIENT_ID } from '@/config';
import { BusinessException } from '@mud/contracts/http';

export interface LoginParams {
  password: string;
  username: string;
}

export interface LoginResult {
  access_token: string;
  client_id: string;
  expire_in: number;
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
    async devices() {
      return client.get<PageResult<UserDevice>>('/system/user/device');
    },
    async getInfo() {
      return client.get<null | UserInfoResponse>('/system/user/getInfo');
    },
    async login(params: LoginParams, deviceId: string) {
      const result = await client.post<LoginResult>(
        '/auth/login',
        {
          clientId: APP_CLIENT_ID,
          deviceId,
          deviceType: 'app',
          grantType: 'password',
          password: params.password,
          username: params.username,
        },
        {
          encrypt: true,
          errorMessageMode: 'none',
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
      });
    },
    async markMessageRead(id: string) {
      return client.post<void>(
        `/resource/message/read/${encodeURIComponent(id)}`,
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
    async messages(query: PageQuery & { isRead?: boolean; type?: string }) {
      const page = await client.get<PageResult<MobileMessage>>(
        '/resource/message/page',
        {
          params: query,
        },
      );
      const unread = await client
        .get<{ count: number }>('/resource/message/unread-count', {
          errorMessageMode: 'none',
        })
        .catch(() => null);
      return {
        ...page,
        unreadCount: unread?.count ?? 0,
      } satisfies MobileMessagePage;
    },
    async mobileTask(taskId: string) {
      return client.get<MobileTaskDetailPayload>(
        `/workflow/task/mobile/${encodeURIComponent(taskId)}`,
      );
    },
    async registerDevice(descriptor: DeviceDescriptor) {
      return client.post<UserDevice>('/system/user/device', descriptor, {
        errorMessageMode: 'none',
      });
    },
    async revokeDevice(deviceId: string) {
      return client.delete<void>(
        `/system/user/device/${encodeURIComponent(deviceId)}`,
        undefined,
        {
          errorMessageMode: 'none',
        },
      );
    },
    async tasks(kind: TaskKind, query: PageQuery) {
      return client.get<PageResult<WorkflowTaskRecord>>(taskEndpoints[kind], {
        params: query,
      });
    },
    async unreadMessages() {
      const result = await client.get<{ count: number }>(
        '/resource/message/unread-count',
      );
      return result?.count ?? 0;
    },
  };
}

export type MobileApi = ReturnType<typeof createMobileApi>;

export async function completeMobileTask(
  client: ApplicationRuntime['http'],
  input: MobileTaskDecision,
): Promise<void> {
  return client.post<void>(
    '/workflow/task/completeTask',
    {
      message: input.message,
      skipType: input.action === 'approve' ? 'PASS' : 'REJECT',
      taskId: input.taskId,
    },
    {
      expectedVersion: input.expectedVersion,
      idempotencyKey: input.idempotencyKey,
    },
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
