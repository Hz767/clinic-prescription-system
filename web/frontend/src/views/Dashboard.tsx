import { useEffect, useState } from 'react'
import { Card, Descriptions, Empty, Spin, Tag } from 'antd'
import { ping } from '../api/auth'
import { useAuthStore } from '../stores/auth'

interface PingData {
  message: string
  user: string
}

export default function Dashboard() {
  const user = useAuthStore((s) => s.user)
  const [data, setData] = useState<PingData | null>(null)
  const [loading, setLoading] = useState(true)

  useEffect(() => {
    ping()
      .then(setData)
      .catch(() => setData(null))
      .finally(() => setLoading(false))
  }, [])

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
      <Card title="连接状态">
        <Spin spinning={loading}>
          {data ? (
            <Descriptions column={1} size="small">
              <Descriptions.Item label="服务端状态">
                <Tag color="green">在线 · {data.message}</Tag>
              </Descriptions.Item>
              <Descriptions.Item label="当前用户">{data.user}</Descriptions.Item>
              <Descriptions.Item label="登录身份">
                {user?.displayName ?? user?.username}
              </Descriptions.Item>
            </Descriptions>
          ) : (
            <Empty description="后端未连通（请先启动 Clinic.Api）" />
          )}
        </Spin>
      </Card>
      <Card title="Phase 0 里程碑">
        <ul style={{ lineHeight: 2, margin: 0, paddingLeft: 20 }}>
          <li>web/backend：链接复用 Domain / Application / Shared 内核，无 WPF 依赖编译通过</li>
          <li>JWT 认证管道打通：匿名健康检查 200、受保护端点无 token 401、带 token 200</li>
          <li>web/frontend：React + TS + Vite + Ant Design 骨架与登录/路由/主布局</li>
          <li>下一步：Phase 1 接入 AuthService 真实认证 + 患者/处方核心闭环</li>
        </ul>
      </Card>
    </div>
  )
}