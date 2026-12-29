# 敌人行为树（Unity Behavior）说明 · [BT]

> 这个目录里的东西全部标了 `[BT]`，在任何编辑器里搜 **`[BT]`** 就能把行为树相关的代码、注释点全找出来。

---

## 1. 一张图看懂分工

```
Unity Behavior 图 (Assets/Behavior/EnemyBT.asset)      ← 决策：现在该干什么
        │  节点读 / 写
        ▼
Assets/Scripts/EnemyBT/*.cs   （本目录）              ← 把决策翻译成一次具体动作
        │
        ▼
EnemyController（感知 + 移动 + 施法）→ MagicComboRunner（连招节奏）→ Animator / 对象池
```

一句话原则：**搬走判断，留下执行**。

- 判断（该追还是该打、CD 好没好）→ 行为树 + 本目录的节点
- 执行（怎么走向一个点、这一招播到第几帧、什么时候真的发出弹体）→ `EnemyController` / `MagicComboRunner`，一行没改

---

## 2. 文件清单

| 文件 | 角色 | 什么时候看它 |
| --- | --- | --- |
| `EnemyCheckTargetAction.cs` | 节点：有没有目标 | 「有目标却不追」 |
| `EnemyChaseTargetAction.cs` | 节点：沿 NavMesh 追 | 「追不到 / 卡住 / 不打了」 |
| `EnemyAttackTargetAction.cs` | 节点：放一次攻击 | 「进了范围不出手 / 一直不出手」 |
| `EnemyPatrolAction.cs` | 节点：巡逻 | 「没目标也不巡逻」 |
| `EnemyAttackDefinition.cs` | 数据：一种攻击方式（射程/CD/真空期/动作表） | 加新招式、调数值 |
| `EnemyAttackLoadout.cs` | 运行时：算 CD 与真空期 | 「CD 不生效 / 一直不开打」 |

节点 = 图上的方块。数据类不画在图上，挂在 Enemy 物体上。

---

## 3. 树的结构（现状）

```
Repeat                          ← 整棵树跑完就再来一遍（没有它，树只跑一次）
└─ Try In Order                 ← 按顺序试，第一个不返回 Failure 的就采用
   ├─ Sequence [检查目标, 追击]   ← 有目标：追
   ├─ 攻击目标                    ← 进范围能打：打（打完上 CD + 真空期）
   └─ Sequence [巡逻]            ← 没目标：巡逻
```

**关键语义（踩过坑）**：`Try In Order` 一旦某个子节点返回 `Running`，就只 tick 那一个；
所以任何「会一直跑」的分支都必须在条件不满足时主动返回 `Failure` 让位。
追击节点进攻击距离返回 `Failure`、巡逻节点发现目标返回 `Failure`，都是这个原因。

---

## 4. 加一种新攻击方式（不用改代码）

1. Project 右键 → `Create > Enemy > Attack Definition`，命名如 `Attack_Fireball`
2. 填数值：
   - `range`：玩家进这个距离才能用这招（不同招式可以不一样，近战 2、远程 12 都行）
   - `cooldown`：这招用完多久能再用
   - `vacuumAfter`：用完之后**整只敌人**强制待机多久
   - `clips`：动作表，按顺序放完才算一次攻击结束
3. 拖进 Enemy 物体上 `Enemy Attack Loadout` 的 `Attacks` 列表
4. 完事。列表靠前的优先，挑招、CD、真空期全部自动生效。

---

## 5. 还没做的（下一步）

- [ ] **真空期分支**：现在真空期只是「不出手」，还没有专门的待机表现（需求里说的是「进入特定的待机状态」）
- [ ] **瞬移**：作为攻击表里的一条，无伤害、朝玩家 ±60 度偏移；结束后发一次「连锁通行证」，允许立刻接下一招
- [ ] **脱战**：目标给出索敌范围 → 原地驻留一段时间 → 回最近的巡逻点
- [ ] 巡逻点用 NavMesh 路径（现在巡逻是直线走，遇到墙会卡）

---

## 6. 常见故障对照表

| 表现 | 先查这里 |
| --- | --- |
| 图在跑但敌人不动 | 黑板 `Target` 有没有值；节点的 `Agent` 是不是 Self |
| 只巡逻不追 | 追击分支前面那个节点是否一直 `Running` 不让位 |
| 进范围站着不打 | `Try In Order` 里攻击节点的**顺序**；追击节点是否返回了 `Success` |
| 出手了但动画定格 | `EnemyController.PlayLocomotion` 的 `locoState` 有没有被 `PlayComboClip` 清掉 |
| 一直不出手 | `EnemyAttackLoadout` 是否挂在 Enemy 上、`Attacks` 列表是不是空的 |
| 追着追着卡墙 | NavMesh 有没有烘焙、拐点判定 `CornerReach` 是否太大 |
| Console 每帧报 `SpeedMagnitude` | 包里内置导航节点的 `Animator Speed Param` 没清空（本工程用自定义节点，通常不会遇到） |