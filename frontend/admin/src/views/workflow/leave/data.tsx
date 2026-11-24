import type { VxeGridProps } from 'vxe-table';

import { OptionsTag } from '@/components/table';
import { DictEnum } from '@/constants';
import { dayCell } from '@/utils';
import { renderDict } from '@/utils/render';

export const leaveTypeOptions = [
  { label: '病假 😷', value: '1' },
  { label: '事假 🖥', value: '2' },
  { label: '年假 🏝', value: '3' },
  { label: '婚假 💒', value: '4' },
  { label: '产假 🤰', value: '5' },
  { label: '其他 🤔', value: '7' },
];

/**
 * 请假示例绑定的流程编码。
 *
 * 业务页面与流程定义是编译期绑定关系（同 register.ts 的 formPath 映射），不提供用户可选的流程下拉：
 * 一是防止用请假单数据去发起别的流程，二是避免依赖 workflow:definition:list 权限。
 * 与安装种子（WorkflowInstallSeedContributor.DemoFlowCode）的 flow_code 保持一致。
 */
export const LEAVE_FLOW_CODE = 'demo_leave';

export const columns: VxeGridProps['columns'] = [
  { type: 'checkbox', width: 60 },
  {
    type: 'seq',
    title: '序号',
    width: 50,
    align: 'center',
  },
  {
    title: '请假类型',
    field: 'leaveType',
    slots: {
      default: ({ row }) => {
        return <OptionsTag options={leaveTypeOptions} value={row.leaveType} />;
      },
    },
  },
  {
    title: '开始时间',
    field: 'startDate',
    formatter: dayCell,
  },
  {
    title: '结束时间',
    field: 'endDate',
    formatter: dayCell,
  },
  {
    title: '请假天数',
    field: 'leaveDays',
    formatter: ({ cellValue }) => `${cellValue}天`,
  },
  {
    title: '请假原因',
    field: 'remark',
  },
  {
    title: '流程状态',
    field: 'status',
    slots: {
      default: ({ row }) => {
        return renderDict(row.status, DictEnum.WF_BUSINESS_STATUS);
      },
    },
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
    resizable: false,
    width: 'auto',
  },
];
