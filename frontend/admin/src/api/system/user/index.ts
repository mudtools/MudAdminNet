import type { ID, IDS, PageQuery, PageResult } from '@/api/common';

import type {
  DeptTree,
  ResetPwdParam,
  User,
  UserImportParam,
  UserInfoResponse,
} from './model';

import { commonExport, ContentTypeEnum } from '@/api/helper';
import { runtime } from '@/runtime';
import { serializeQueryParams } from '@mud/contracts/http';

enum Api {
  deptTree = '/system/user/deptTree',
  listDeptUsers = '/system/user/list/dept',
  root = '/system/user',
  userAuthRole = '/system/user/authRole',
  userExport = '/system/user/export',
  userExportPdf = '/system/user/exportPdf',
  userImport = '/system/user/importData',
  userImportTemplate = '/system/user/importTemplate',
  userList = '/system/user/list',
  userResetPassword = '/system/user/resetPwd',
  userStatusChange = '/system/user/changeStatus',
}

/**
 *  获取用户列表
 * @param params
 * @returns User
 */
export function userList(params?: PageQuery) {
  return runtime.http.get<PageResult<User>>(Api.userList, { params });
}

/**
 * 导出excel
 * @param data data
 * @returns blob
 */
export function userExport(data: Partial<User>) {
  return commonExport(Api.userExport, data);
}

/**
 * 导出 PDF
 * @param data data
 * @returns blob
 */
export function userExportPdf(data: Partial<User>) {
  return commonExport(Api.userExportPdf, data);
}

/**
 * 从excel导入用户
 * @param data
 * @returns void
 */
export function userImportData(data: UserImportParam) {
  return runtime.http.post<{ code: number; msg: string }>(
    Api.userImport,
    data,
    {
      headers: {
        'Content-Type': ContentTypeEnum.FORM_DATA,
      },
      isTransformResponse: false,
    },
  );
}

/**
 * 下载用户导入模板
 * @returns blob
 */
export function downloadImportTemplate() {
  return runtime.http.post<Blob>(
    Api.userImportTemplate,
    {},
    {
      isTransformResponse: false,
      responseType: 'blob',
    },
  );
}

/**
 * 查询用户详情及角色、岗位选项
 * @param userId 用户ID
 * @returns 用户信息
 */
export function findUserInfo(userId: ID) {
  return runtime.http.get<UserInfoResponse>(`${Api.root}/${userId}`);
}

/**
 * 新增用户
 * @param data data
 * @returns void
 */
export function userAdd(data: Partial<User>) {
  return runtime.http.postWithMsg<void>(Api.root, data);
}

/**
 * 更新用户
 * @param data data
 * @returns void
 */
export function userUpdate(data: Partial<User>) {
  return runtime.http.putWithMsg<void>(Api.root, data);
}

/**
 * 更新用户状态
 * @param data data
 * @returns void
 */
export function userStatusChange(data: Partial<User>) {
  const requestData = {
    userId: data.userId,
    status: data.status,
  };
  return runtime.http.putWithMsg<void>(Api.userStatusChange, requestData);
}

/**
 * 删除用户
 * @param userIds 用户ID数组
 * @returns void
 */
export function userRemove(userIds: IDS) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${userIds}`);
}

/**
 * 重置用户密码 需要加密
 * @param data
 * @returns void
 */
export function userResetPassword(data: ResetPwdParam) {
  return runtime.http.putWithMsg<void>(Api.userResetPassword, data, {
    encrypt: true,
  });
}

/**
 * 查询用户授权角色（含 roleIds 回显与全部候选角色）
 * @param userId 用户ID
 */
export function getUserAuthRole(userId: ID) {
  return runtime.http.get<UserInfoResponse>(`${Api.userAuthRole}/${userId}`);
}

/**
 * 整体替换用户角色（角色集合走 query，与 PUT /system/user/authRole?userId=&roleIds= 对齐）
 * @param userId 用户ID
 * @param roleIds 角色ID集合
 */
export function userAuthRoleUpdate(userId: ID, roleIds: IDS) {
  return runtime.http.putWithMsg<void>(Api.userAuthRole, undefined, {
    params: { roleIds, userId },
    paramsSerializer: serializeQueryParams,
  });
}

/**
 * 获取部门树
 * @param params status 可选：归属场景传 '0' 只取正常部门，筛选场景不传保留全量
 * @returns 部门树数组
 */
export function getDeptTree(params?: { status?: string }) {
  return runtime.http.get<DeptTree[]>(Api.deptTree, { params });
}

/**
 * 获取部门下的所有用户信息
 */
export function listUserByDeptId(deptId: ID) {
  return runtime.http.get<User[]>(`${Api.listDeptUsers}/${deptId}`);
}
