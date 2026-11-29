import { useEffect, useMemo } from 'react'
import { Button, Layout, Menu, Space, Tag, Typography, message } from 'antd'
import {
  AppstoreOutlined,
  AuditOutlined,
  MedicineBoxOutlined,
  DeploymentUnitOutlined,
  DashboardOutlined,
  FileTextOutlined,
  LogoutOutlined,
  SettingOutlined,
  UserOutlined,
} from '@ant-design/icons'
import { Outlet, useLocation, useNavigate, Navigate } from 'react-router-dom'
import { ping } from '../api/auth'
import { useAuthStore } from '../stores/auth'

const { Header, Sider, Content } = Layout

// 与 WPF 版 Alt+D1~7 对应的七大模块占位
const modules = [
  { key: '/', icon: <DashboardOutlined />, label: '工作台' },
  { key: '/patients', icon: <UserOutlined />, label: '患者管理' },
  { key: '/prescription', icon: <FileTextOutlined />, label: '处方开具' },
  { key: '/inventory', icon: <MedicineBoxOutlined />, label: '库存管理' },
  { key: '/billing', icon: <AuditOutlined />, label: '收费结算' },
  { key: '/reports', icon: <AppstoreOutlined />, label: '经营报表' },
  { key: '/personality', icon: <SettingOutlined />, label: '医生个性化' },
  { key: '/ai', icon: <DeploymentUnitOutlined />, label: 'AI 辅助' },
]

export default function MainLayout() {
  const token = useAuthStore((s) => s.token)
  const user = useAuthStore((s) => s.user)
  const clear = useAuthStore((s) => s.clear)
  const navigate = useNavigate()
  const location = useLocation()

  const selectedKey = useMemo(
    () => modules.find((m) => m.key === location.pathname)?.key ?? '/',
    [location.pathname],
  )

  useEffect(() => {
    // 进入工作台时校验一次登录态，若 401 则由拦截器重定向到登录页
    if (selectedKey === '/') {
      ping().catch(() => undefined)
    }
  }, [selectedKey])

  if (!token) {
    return <Navigate to="/login" replace />
  }

  const onLogout = () => {
    clear()
    void message.success('已退出登录')
    navigate('/login', { replace: true })
  }

  return (
    <Layout style={{ height: '100vh' }}>
      <Sider collapsible theme="dark">
        <div style={{ color: '#fff', fontWeight: 600, padding: 16, fontSize: 15 }}>
          陈医生诊所 · Web
        </div>
        <Menu
          theme="dark"
          mode="inline"
          selectedKeys={[selectedKey]}
          items={modules}
          onClick={(e) => navigate(e.key)}
        />
      </Sider>
      <Layout>
        <Header
          style={{ background: '#fff', padding: '0 24px', display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}
        >
          <Typography.Text strong>Web 版 · Phase 3 医生个性化</Typography.Text>
          <Space>
            <Tag color="green" icon={<UserOutlined />}>
              {user?.displayName ?? user?.username ?? '未知用户'}
            </Tag>
            {user && (
              <Tag variant="outlined" color={user.role === 'Readonly' ? 'default' : 'processing'}>
                {user.role === 'Readonly' ? '只读' : user.role === 'Doctor' ? '医生' : user.role === 'Nurse' ? '护士' : user.role}
              </Tag>
            )}
            <Button icon={<LogoutOutlined />} onClick={onLogout}>
              退出
            </Button>
          </Space>
        </Header>
        <Content style={{ margin: 16, overflow: 'auto' }}>
          <Outlet />
        </Content>
      </Layout>
    </Layout>
  )
}