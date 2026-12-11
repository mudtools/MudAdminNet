import type { ID } from '@mud/contracts';

interface BasicOption {
  label: string;
  value: string;
}

type SelectOption = BasicOption;

type TabOption = BasicOption;

interface BasicUserInfo {
  /**
   * 头像
   */
  avatar: string;
  avatarUrl: string;
  /**
   * 邮箱
   */
  email: string;
  /**
   * 用户权限
   */
  permissions: string[];
  /**
   * 用户昵称
   */
  realName: string;
  /**
   * 用户角色
   */
  roles: string[];
  /**
   * 用户id
   */
  userId: ID;
  /**
   * 用户名
   */
  username: string;
}

type ClassType =
  Array<ClassType> | boolean | null | object | string | undefined;

type Increment<A extends unknown[]> = [...A, unknown];

type DeepPartial<
  T,
  D extends number = 10,
  C extends unknown[] = [],
> = C['length'] extends D
  ? T
  : T extends object
    ? {
        [P in keyof T]?: DeepPartial<T[P], D, Increment<C>>;
      }
    : T;

export type {
  BasicOption,
  BasicUserInfo,
  ClassType,
  DeepPartial,
  SelectOption,
  TabOption,
};
