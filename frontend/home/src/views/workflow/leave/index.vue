<script setup lang="ts">
import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { Page, SearchForm } from '@mud/ui/business';
import { LeaveApplicationsView, LeaveDescription } from '@mud/workflow/views';
import { Button, Drawer } from 'antdv-next';

import { readBusinessId, withoutBusinessId } from './route-query';

defineOptions({ name: 'BizLeaveApplications' });

const route = useRoute();
const router = useRouter();
const businessId = computed(() => readBusinessId(route.query.businessId));
const fields = [{ label: '申请编号', name: 'applyCode' }];

function closeDetail() {
  void router.replace({
    hash: route.hash,
    path: route.path,
    query: withoutBusinessId(route.query),
  });
}

function handleSubmit(
  values: Record<string, any>,
  draft: Record<string, any>,
  search: () => void,
) {
  draft.applyCode = values.applyCode ?? '';
  search();
}
</script>

<template>
  <Page
    description="填写请假信息并提交审批，可在「我的申请」中查看进度"
    icon="icon-[lucide--calendar-days]"
    title="请假申请"
  >
    <LeaveApplicationsView>
      <template #filters="{ canCreate, draft, openCreate, reset, search }">
        <SearchForm
          :fields="fields"
          :keyword="false"
          @reset="reset"
          @submit="handleSubmit($event, draft, search)"
        >
          <template #toolbar>
            <Button v-if="canCreate" type="primary" @click="openCreate">
              发起请假
            </Button>
          </template>
        </SearchForm>
      </template>
    </LeaveApplicationsView>

    <Drawer
      :open="businessId !== undefined"
      size="min(640px, 100vw)"
      title="请假详情"
      @close="closeDetail"
    >
      <LeaveDescription v-if="businessId" :business-id="businessId" />
    </Drawer>
  </Page>
</template>
