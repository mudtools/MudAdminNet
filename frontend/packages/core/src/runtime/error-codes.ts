/**
 * 后端平台级错误码（与 `MudAdmin.SharedKernel.Exceptions.ErrorCodes` 一一对应）。
 */
export const PLATFORM_ERROR_CODES = {
  clientDisabled: 'CLIENT_DISABLED',
  domainMismatch: 'DOMAIN_MISMATCH',
  entryForbidden: 'ENTRY_FORBIDDEN',
  sessionRevoked: 'SESSION_REVOKED',
  versionUnsupported: 'VERSION_UNSUPPORTED',
} as const;

export type PlatformErrorCode =
  (typeof PLATFORM_ERROR_CODES)[keyof typeof PLATFORM_ERROR_CODES];

/**
 * 前端应执行的动作（判别联合，避免三端各写一套 if/else）：
 * - stay：停留原页并提示（入口票据无权限）
 * - maintenance：登录页维护态（客户端被停用）
 * - clearSession：清本端会话并回登录页（会话被撤销）
 * - upgrade：升级提示（客户端版本过低）
 * - forbidden：403（域不匹配）
 */
export type PlatformErrorAction =
  | { kind: 'clearSession' }
  | { kind: 'forbidden' }
  | { kind: 'maintenance' }
  | { kind: 'stay'; message: string }
  | { kind: 'upgrade'; minVersion?: string };

export function resolvePlatformError(
  errorCode: null | string | undefined,
): null | PlatformErrorAction {
  switch (errorCode) {
    case PLATFORM_ERROR_CODES.clientDisabled: {
      return { kind: 'maintenance' };
    }
    case PLATFORM_ERROR_CODES.domainMismatch: {
      return { kind: 'forbidden' };
    }
    case PLATFORM_ERROR_CODES.entryForbidden: {
      return { kind: 'stay', message: '当前账号无权进入该入口' };
    }
    case PLATFORM_ERROR_CODES.sessionRevoked: {
      return { kind: 'clearSession' };
    }
    case PLATFORM_ERROR_CODES.versionUnsupported: {
      return { kind: 'upgrade' };
    }
    default: {
      return null;
    }
  }
}
