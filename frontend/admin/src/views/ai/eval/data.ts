import type { AiEvalRunView, AiEvalSetView } from '@mud/contracts/ai';
import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

export const setColumns: VxeGridProps<AiEvalSetView>['columns'] = [
  {
    align: 'center',
    title: 'pages.common.serial',
    type: 'seq',
    width: 60,
  },
  {
    field: 'name',
    minWidth: 220,
    showOverflow: 'tooltip',
    title: 'pages.ai.eval.columnName',
  },
  {
    field: 'agentId',
    minWidth: 150,
    slots: { default: 'agent' },
    title: 'pages.ai.eval.columnAgent',
  },
  {
    field: 'casesCount',
    title: 'pages.ai.eval.columnCases',
    width: 90,
  },
  {
    field: 'ownerUserId',
    title: 'pages.ai.eval.columnOwner',
    width: 110,
  },
  {
    field: 'createTime',
    formatter: dateCell,
    title: 'pages.ai.eval.columnCreateTime',
    width: 170,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 320,
  },
];

export const runColumns: VxeGridProps<AiEvalRunView>['columns'] = [
  {
    align: 'center',
    title: 'pages.common.serial',
    type: 'seq',
    width: 60,
  },
  {
    field: 'strategyLabel',
    minWidth: 140,
    showOverflow: 'tooltip',
    title: 'pages.ai.eval.columnStrategy',
  },
  {
    field: 'status',
    slots: { default: 'status' },
    title: 'pages.ai.eval.columnStatus',
    width: 110,
  },
  {
    field: 'avgScore',
    slots: { default: 'score' },
    title: 'pages.ai.eval.columnScore',
    width: 110,
  },
  {
    field: 'passedCases',
    slots: { default: 'passed' },
    title: 'pages.ai.eval.columnPassed',
    width: 130,
  },
  {
    field: 'startedAt',
    formatter: dateCell,
    title: 'pages.ai.eval.columnStartedAt',
    width: 170,
  },
  {
    field: 'finishedAt',
    formatter: dateCell,
    title: 'pages.ai.eval.columnFinishedAt',
    width: 170,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 120,
  },
];
