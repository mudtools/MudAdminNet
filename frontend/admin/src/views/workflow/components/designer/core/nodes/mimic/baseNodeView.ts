// @ts-nocheck 上游非严格模式 vendored 源码，类型不入本仓门禁；行为由契约单测锁定（见 UPSTREAM.md）
import { HtmlNode } from "@logicflow/core";
import { createApp, h } from 'vue';
import { getMimicClickOutside, getMimicNodeComponent } from './node-view-registry';

export class BaseNodeView extends HtmlNode {

  constructor(props) {
    super(props)
    this.isMounted = false
    this.r = h(getMimicNodeComponent(), {
      text: props.model.inputData,
      permissionFlag: props.model.properties.permissionFlag,
      chartStatusColor: props.model.properties.chartStatusColor,
      status: props.model.properties.status,
      type: props.model.type,
      fill: props.model.getNodeStyle().fill,
      stroke: props.model.getNodeStyle().stroke,
      onUpdateNodeName: (nodeName) => {
        props.model.text.value = nodeName
        props.graphModel.eventCenter.emit("update:nodeName", {id: props.model.id, nodeName: nodeName});
      },
      onEditNode: () => {
        props.graphModel.eventCenter.emit("edit:node", {id: props.model.id, click: true});
      },
      onDeleteNode: () => {
        props.graphModel.eventCenter.emit("delete:node", {id: props.model.id});
      }
    })
    this.app = createApp({
      render: () => this.r
    })
    const clickOutside = getMimicClickOutside();
    if (clickOutside) {
      this.app.directive('click-outside', clickOutside);
    }
  }

  shouldUpdate() {
    const currentProperties = JSON.parse(this.currentProperties)
    if (this.preProperties) {
      const preProperties = JSON.parse(this.preProperties)
      let flag = false
      if (currentProperties.permissionFlag !== preProperties.permissionFlag) {
        this.preProperties = this.currentProperties;
        flag = true
      }
      if (this.props.model.text.value!== this.preText) {
        this.preText = this.props.model.text.value
        flag = true
      }
      return flag
    }

    this.preProperties = this.currentProperties;
    this.preText = this.props.model.text.value
    return true;
  }


  setHtml(rootEl) {
    if (!this.isMounted) {
      this.isMounted = true
      const node = document.createElement('div')
      rootEl.appendChild(node)
      this.app.mount(node)
    } else {
      this.r.component.props.text = this.props.model.text.value
      this.r.component.props.permissionFlag = this.props.model.properties.permissionFlag
    }
  }
}

