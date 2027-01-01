import type {
  AiChatSessionOpsItem,
  AiEvalRunOpsItem,
  AiWorkflowRunOpsItem,
} from '@mud/contracts/ai';
import type { VxeGridProps } from 'vxe-table';

import { dateCell } from '@mud/foundation';

export const sessionColumns: VxeGridProps<AiChatSessionOpsItem>['columns'] = [
  {
    align: 'center',
    title: 'pages.common.serial',
    type: 'seq',
    width: 60,
  },
  {
    field: 'title',
    minWidth: 200,
    showOverflow: 'tooltip',
    title: 'pages.ai.runRecords.session.columnTitle',
  },
  {
    field: 'sessionId',
    minWidth: 180,
    showOverflow: 'tooltip',
    title: 'pages.ai.runRecords.session.columnSessionId',
  },
  {
    field: 'userId',
    minWidth: 130,
    showOverflow: 'tooltip',
    slots: { default: 'user' },
    title: 'pages.ai.runRecords.session.columnUser',
  },
  {
    field: 'modelKey',
    minWidth: 130,
    showOverflow: 'tooltip',
    title: 'pages.ai.runRecords.session.columnModel',
  },
  {
    field: 'agentId',
    minWidth: 140,
    showOverflow: 'tooltip',
    slots: { default: 'agent' },
    title: 'pages.ai.runRecords.session.columnAgent',
  },
  {
    field: 'scopeKind',
    minWidth: 140,
    showOverflow: 'tooltip',
    slots: { default: 'scope' },
    title: 'pages.ai.runRecords.session.columnScope',
  },
  {
    field: 'turnCount',
    title: 'pages.ai.runRecords.session.columnTurns',
    width: 80,
  },
  {
    field: 'inputTokens',
    slots: { default: 'tokens' },
    title: 'pages.ai.runRecords.session.columnTokens',
    width: 140,
  },
  {
    field: 'lastMessageAt',
    formatter: dateCell,
    title: 'pages.ai.runRecords.session.columnLastMessageAt',
    width: 170,
  },
  {
    field: 'createTime',
    formatter: dateCell,
    title: 'pages.ai.runRecords.session.columnCreateTime',
    width: 170,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 100,
  },
];

export const workflowRunColumns: VxeGridProps<AiWorkflowRunOpsItem>['columns'] =
  [
    {
      align: 'center',
      title: 'pages.common.serial',
      type: 'seq',
      width: 60,
    },
    {
      field: 'runKey',
      minWidth: 230,
      showOverflow: 'tooltip',
      title: 'pages.ai.runRecords.workflow.columnRunKey',
    },
    {
      field: 'source',
      slots: { default: 'source' },
      title: 'pages.ai.runRecords.workflow.columnSource',
      width: 110,
    },
    {
      field: 'status',
      slots: { default: 'status' },
      title: 'pages.ai.runRecords.workflow.columnStatus',
      width: 120,
    },
    {
      field: 'orchestrationMode',
      title: 'pages.ai.runRecords.workflow.columnMode',
      width: 100,
    },
    {
      field: 'agentId',
      slots: { default: 'agent' },
      title: 'pages.ai.runRecords.workflow.columnAgent',
      width: 130,
    },
    {
      field: 'usedNodes',
      slots: { default: 'nodes' },
      title: 'pages.ai.runRecords.workflow.columnNodes',
      width: 100,
    },
    {
      field: 'usedTokens',
      slots: { default: 'tokens' },
      title: 'pages.ai.runRecords.workflow.columnTokens',
      width: 140,
    },
    {
      field: 'jobId',
      minWidth: 150,
      showOverflow: 'tooltip',
      slots: { default: 'assoc' },
      title: 'pages.ai.runRecords.workflow.columnAssoc',
    },
    {
      field: 'errorCode',
      minWidth: 130,
      showOverflow: 'tooltip',
      title: 'pages.ai.runRecords.workflow.columnError',
    },
    {
      field: 'startedAt',
      formatter: dateCell,
      title: 'pages.ai.runRecords.columnStartedAt',
      width: 170,
    },
    {
      field: 'finishedAt',
      formatter: dateCell,
      title: 'pages.ai.runRecords.columnFinishedAt',
      width: 170,
    },
    {
      field: 'createTime',
      formatter: dateCell,
      title: 'pages.ai.runRecords.columnCreateTime',
      width: 170,
    },
    {
      field: 'action',
      fixed: 'right',
      slots: { default: 'action' },
      title: 'pages.common.action',
      width: 110,
    },
  ];

export const evalRunColumns: VxeGridProps<AiEvalRunOpsItem>['columns'] = [
  {
    align: 'center',
    title: 'pages.common.serial',
    type: 'seq',
    width: 60,
  },
  {
    field: 'evalSetName',
    minWidth: 180,
    showOverflow: 'tooltip',
    title: 'pages.ai.runRecords.eval.columnEvalSet',
  },
  {
    field: 'strategyLabel',
    minWidth: 140,
    showOverflow: 'tooltip',
    title: 'pages.ai.runRecords.eval.columnStrategy',
  },
  {
    field: 'status',
    slots: { default: 'status' },
    title: 'pages.ai.runRecords.eval.columnStatus',
    width: 110,
  },
  {
    field: 'passedCases',
    slots: { default: 'passed' },
    title: 'pages.ai.runRecords.eval.columnPassed',
    width: 120,
  },
  {
    field: 'avgScore',
    slots: { default: 'score' },
    title: 'pages.ai.runRecords.eval.columnScore',
    width: 100,
  },
  {
    field: 'errorMessage',
    minWidth: 180,
    showOverflow: 'tooltip',
    title: 'pages.ai.runRecords.eval.columnError',
  },
  {
    field: 'startedAt',
    formatter: dateCell,
    title: 'pages.ai.runRecords.columnStartedAt',
    width: 170,
  },
  {
    field: 'finishedAt',
    formatter: dateCell,
    title: 'pages.ai.runRecords.columnFinishedAt',
    width: 170,
  },
  {
    field: 'createTime',
    formatter: dateCell,
    title: 'pages.ai.runRecords.columnCreateTime',
    width: 170,
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: 'pages.common.action',
    width: 110,
  },
];
