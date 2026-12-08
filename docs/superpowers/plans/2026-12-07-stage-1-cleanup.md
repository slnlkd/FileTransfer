# 第一阶段清理 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 清理已确认无调用的代码和可再生的旧构建产物，保留现有功能与发布恢复能力。

**Architecture:** 沿用现有四个应用和共享代码结构。本阶段只移除无入口的画图分支、仓库内未调用的辅助方法及明确的旧构建目录，不调整协议、仓储和并发模型。

**Tech Stack:** .NET 10、WPF、PowerShell。

**Spec:** 当前对话已确认的架构分析和分阶段执行要求。

## Global Constraints

- 保留工作区已有改动和本地 publishing.json，不提交或上传服务器。
- 保留旧标注协议、数据库诊断接口、JSON 仓储和两个文件传输项目。
- 保留 artifacts/updates 下全部版本、artifacts/publish/current-release.json 及最新服务端部署包。
- 删除前核对绝对路径位于本仓库 artifacts 中；执行策略拒绝时停止该项，不绕过限制。

## Review Focus

- 图片右键复制和 Ctrl+C 继续提供文件、图像两种剪贴板格式。
- 图片复制期间的取消和错误提示仍有效。
- 原生 COM 接口和 WPF 重写方法不因文本搜索无调用而被删除。
- 旧客户端接口仍可调用，发布记录指向的清单和更新包保持不变。
- 此前的目录重构和发布配置修复不受本次清理影响。

## Task 1: 删除无调用代码

- [x] 再次检索生产代码、XAML 和测试的调用。
- [x] 在 Shared/ImageViewer.cs 将图片复制整理为 CopyImageAsync，移除画图分支和启动辅助方法。
- [x] 删除 Shared/RemoteDragData.cs 的 FormatId 和 Transfer.Core/Remote/RemoteFileClient.cs 的 ClearProtocolWarning。
- [x] 检查差异，保留图片解码、剪贴板双格式、取消及异常处理。

## Task 2: 清理旧产物

- [x] 核对当前发布清单和更新包指纹，记录保留范围。
- [x] 盘点旧时间戳服务端构建、旧专用发布客户端和旧发布验证工具。
- [x] 清理确认的目录，记录释放空间或执行阻碍。

结果：清理 28 个目录，按删除前文件长度合计约 3.84 GiB。逐目录清单在本机 `artifacts/stage-1-cleanup-inventory.json`。
当前发布仍为 2.2.0，发布记录、清单和 ZIP 指纹复核一致；35 个更新版本目录及 server-1.6.21 部署目录均保留。

## Task 3: 验证与汇报

- [x] Release 构建。
- [x] 冒烟测试及完整 WPF 窗口回归。
- [x] 复核当前发布包未改变，并汇报第一阶段结果。

验证结果：Release 构建 0 警告、0 错误；195 项冒烟检查和完整 WPF 回归通过，包含图片菜单仅保留复制、图片和原文件双格式复制，以及远程拖出和文件夹复制。
本阶段完成，第二阶段的依赖组装与生命周期改造尚未开始。
