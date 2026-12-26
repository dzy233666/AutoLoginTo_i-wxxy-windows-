# GitHub 操作指南（本仓库用）

本指南写给**维护本仓库的人**（目前就是作者本人 + 愿意帮忙的同学）。
命令默认在 Git Bash 或任意终端里执行；`<你的用户名>`、`<仓库名>` 等尖括号内容表示"按你的实际情况替换"。
本文档也随仓库一起提交，改完记得提交（见第 3 节）。

---

## 0. 先建立直觉：一个动作的四步

```
你的改动文件
   │  git add        （把改动放进"暂存区/待提交"）
   ▼
暂存区
   │  git commit     （打包成一个"本地提交"，留档）
   ▼
本地仓库（历史）
   │  git push       （把本地提交上传到 GitHub 远端）
   ▼
GitHub 仓库
```

反向（从远端拿回来）：`git pull`；换台电脑第一次拿：`git clone`。

---

## 1. 前置条件（本机基本都已满足）

- ✅ 已装 Git（本机 2.52）
- ✅ 已配置提交者身份 `user.name` / `user.email`
- ⚠️ 首次 `git push` 会弹出 **GitHub 登录窗口**（Windows 的 Git 凭据管理器会调起浏览器），
  用你的 GitHub 账号授权**一次**即可，之后自动记住。
- 本仓库没有安装 `gh`（GitHub 官方命令行工具），所以**建仓库走网页**（第 2 节），日常提交推送用纯 git 就够。

---

## 2. 首次发布：建仓库 + 第一次推送

### 2.1 在 GitHub 网页建一个"空仓库"（必须保持为空）

1. 登录 github.com → 右上角 **+** → **New repository**
2. Repository name：建议 `AutoLoginToSchoolWIFI-Windows`
3. 可见性：Public（同学可看、可拉取）或 Private（仅自己），看你要不要分享
4. **不要**勾选 "Add a README file" / ".gitignore" / "license" —— 保持空仓库，避免和本地冲突
5. 点 **Create repository**
6. 页面会显示一行地址，形如 `https://github.com/<你的用户名>/AutoLoginToSchoolWIFI-Windows.git`，记下备用

### 2.2 本地初始化 + 首次推送

> 本仓库已经由我（Claude）代做了 ①②③④，你只需要做 ⑤⑥；若在**别的新仓库**则全部照做：

```bash
# ① 在仓库根目录初始化并起分支名 main
git init -b main
# ② 把所有文件加入暂存（config.json 等敏感文件已被 .gitignore 排除，不会进来）
git add -A
# ③ 创建第一次提交
git commit -m "first commit"
# ④ 把默认分支定名并设好远端地址（替换成你自己的）
git branch -M main
git remote add origin https://github.com/<你的用户名>/<仓库名>.git
# ⑤ 推送到远端（首次会弹浏览器登录，授权即可）
git push -u origin main
# ⑥ 回 GitHub 网页刷新，应能看到文件
```

---

## 3. 日常修改后如何再次提交（最重要，记住这一节）

改完任何文件（脚本、文档）后，在仓库根目录依次执行"三连"：

```bash
git status          # ① 看看改了什么、有没有误加敏感文件（务必扫一眼）
git add -A          # ② 把改动全部加入暂存（只想提交某个文件就写 git add login-wifi.ps1）
git commit -m "说明这次改了什么"   # ③ 本地打包成一次提交
git push            # ④ 上传到 GitHub（等价 git push origin main）
```

常用小命令：

```bash
git log --oneline          # 查看提交历史（一行一个）
git diff                   # 看"还没提交"的改动内容
git status                 # 随时看当前状态
```

改错 / 反悔：

```bash
git checkout -- <文件>     # 丢弃某个文件未提交的改动（不可恢复，谨慎）
git reset HEAD <文件>      # 已 git add 但还没 commit，把文件移出暂存区（改动仍在）
git reset --soft HEAD~1    # 撤销最近一次本地 commit，但保留其改动（尚未 push 时用）
```

提交说明（commit message）建议：用现在时、说清楚"做了什么"，
例如 `fix: 修复外网探测点误判`、`docs: 更新安装说明`、`feat: 新增 reset 脚本`。

---

## 4. 其它常见 GitHub 场景速查

| 场景 | 怎么做 |
|---|---|
| 换台电脑拿到代码 | `git clone https://github.com/<你的用户名>/<仓库名>.git` |
| 从远端拉取别人/别处的更新 | `git pull` |
| 想撤销"还没推送"的最近一次提交 | `git reset --soft HEAD~1` |
| 想删除远端某个文件（如误传了 config.json） | `git rm --cached config.json` → 提交推送；同时确保 `.gitignore` 有它 |
| 给版本打标签 | `git tag v1.0 && git push --tags` |
| 想保留分支/试试新功能 | `git switch -c 新分支名`（详见 Git 教程，非必需） |

---

## 5. 敏感文件红线（务必遵守）

`.gitignore` 已排除以下文件，**永远不要把下面任何文件提交/推送**：

- `config.json` —— 含你的**学号 + 密码**（DPAPI 加密）
- `wxxy-login.log` —— 运行日志，含学号
- `.monitor.stop`

规则：
1. 每次 `git push` 前先 `git status`，确认列表里**没有**上述文件；
2. 若不小心已提交并推送，**立即** `git rm --cached` 提交推送删掉，
   并意识到：**已公开到远端的历史里仍能看到**——若密码敏感，请视为泄露处理（去学校改密码，别无他法彻底抹除远端历史）。
3. 各人自己用 `install.cmd` 填自己的账号，**不要把别人的 config.json 发出去**。

---

## 6. 其它 GitHub 需求怎么跟我（Claude）沟通

把你的**目的**用一句人话说清楚即可，我会先查看再执行。常用说法对照：

| 你想干什么 | 直接对我说 | 我会怎么做 |
|---|---|---|
| 想了解现状 | "看看这个仓库的状态" | 先 `git status` / `git log` 再汇报 |
| 想提交改动 | "我改好了 login-wifi.ps1，帮我提交并推送" | 先 `git diff` 展示改动→你确认→`add/commit/push` |
| 误提交敏感文件 | "不小心把 config.json 提交了，帮我撤掉" | `git rm --cached` + 补 `.gitignore` + 提交，并提醒远端历史风险 |
| 想发布版本 | "打个 tag v1.0 / 建个 release" | 告诉你将执行的命令后执行 |
| 想对齐远端 | "我刚刚在网页/别处也改了" | 先 `git fetch`/`pull` 对齐再继续 |

约定与提醒：
1. **push / 删除 / 发版属于"对外操作"**，我都会先把将要执行的**确切命令**列给你确认，再动手；你也可让我先 `git status` 或加 `--dry-run` 试跑。
2. **涉及账号密码 / Personal Access Token 时，不要贴进对话**——用 GitHub 网页或系统凭据管理器完成登录；我这边只认"你已登录成功"的结果。
3. 如果你自己先在网页/终端手动做了操作，告诉我一声，我会先同步再继续，避免覆盖你的工作。
4. 想让我"大胆直接做"时明确说一句即可，但我仍会先展示要 push 什么、推到哪。

---

## 7. 本仓库初始化记录（已完成首次发布）

- 本地目录：`C:\Users\17103\Desktop\校园网自动登录脚本windows版`
- 远端（公开）：`https://github.com/dzy233666/autologin_test`（你的 GitHub 用户名：`dzy233666`）
- 首次提交：`7851b95 init: Windows 版校园网(i-wxxy)自动登录脚本 + 文档`
- 已完成：`git init`(分支 `main`) → `git remote add origin ...` → `git push -u origin main`
- 日常改完就按第 3 节三连提交推送即可（`git status && git add -A && git commit -m "..." && git push`）
