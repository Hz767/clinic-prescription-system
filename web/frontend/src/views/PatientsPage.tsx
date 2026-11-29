import { useEffect, useState } from 'react'
import { Button, Card, Descriptions, Form, Input, Modal, Radio, Row, Table, Tag, message } from 'antd'
import { UserOutlined } from '@ant-design/icons'
import type { Patient } from '../api/patients'
import { createPatient, getAllPatients, searchPatients } from '../api/patients'

interface CreateForm {
  name: string
  gender: string
  dob?: string
  phone: string
  allergies?: string
  history?: string
  chronicTags?: string
}

const GENDER_COLOR: Record<string, string> = { 男: 'blue', 女: 'magenta' }

export default function PatientsPage() {
  const [list, setList] = useState<Patient[]>([])
  const [loading, setLoading] = useState(false)
  const [keyword, setKeyword] = useState('')
  const [selected, setSelected] = useState<Patient | null>(null)
  const [open, setOpen] = useState(false)
  const [saving, setSaving] = useState(false)
  const [form] = Form.useForm<CreateForm>()

  const loadAll = async () => {
    setLoading(true)
    try {
      setList(await getAllPatients())
    } finally {
      setLoading(false)
    }
  }

  useEffect(() => {
    void loadAll()
  }, [])

  // 300ms 防抖联想搜索（姓名包含 / 手机号）
  const onSearch = async (value: string) => {
    setKeyword(value)
    const kw = value.trim()
    if (!kw) {
      await loadAll()
      return
    }
    setList(await searchPatients(kw))
  }

  const onCreate = async (values: CreateForm) => {
    setSaving(true)
    try {
      const p = await createPatient({
        name: values.name,
        gender: values.gender,
        dob: values.dob || null,
        phone: values.phone,
        allergies: values.allergies?.trim() || null,
        history: values.history?.trim() || null,
        chronicTags: values.chronicTags?.trim() || null,
      })
      setOpen(false)
      form.resetFields()
      void message.success('患者建档成功')
      await loadAll()
      setSelected(p)
    } catch (e: any) {
      void message.error(e?.response?.data?.message || '建档失败')
    } finally {
      setSaving(false)
    }
  }

  const columns = [
    { title: '姓名', dataIndex: 'name' },
    { title: '性别', dataIndex: 'gender', render: (g: string) => <Tag color={GENDER_COLOR[g]}>{g}</Tag> },
    { title: '手机号', dataIndex: 'phone' },
    { title: '过敏史', dataIndex: 'allergies', render: (v: string | null) => (v ? <span style={{ color: '#cf1322' }}>{v}</span> : '—') },
    { title: '基础疾病', dataIndex: 'history', render: (v: string | null) => v || '—' },
    {
      title: '操作',
      key: 'op',
      render: (_: unknown, p: Patient) => <a onClick={() => setSelected(p)}>查看</a>,
    },
  ]

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
      <Card title="患者管理">
        <Row justify="space-between" align="middle">
          <Input.Search
            allowClear
            placeholder="按姓名 / 手机号搜索患者"
            style={{ width: 360 }}
            value={keyword}
            onChange={(e) => onSearch(e.target.value)}
          />
          <Button type="primary" icon={<UserOutlined />} onClick={() => setOpen(true)}>
            新 建
          </Button>
        </Row>
      </Card>

      <Card title={selected ? `患者详情 · ${selected.name}` : '患者列表'} loading={loading}>
        {selected ? (
          <>
            <Descriptions column={2} size="small">
              <Descriptions.Item label="姓名">{selected.name}</Descriptions.Item>
              <Descriptions.Item label="性别">
                <Tag color={GENDER_COLOR[selected.gender]}>{selected.gender}</Tag>
              </Descriptions.Item>
              <Descriptions.Item label="出生日期">{selected.dob || '—'}</Descriptions.Item>
              <Descriptions.Item label="手机号">{selected.phone}</Descriptions.Item>
              <Descriptions.Item label="过敏史">
                {selected.allergies ? <span style={{ color: '#cf1322' }}>{selected.allergies}</span> : '无'}
              </Descriptions.Item>
              <Descriptions.Item label="基础疾病">{selected.history || '无'}</Descriptions.Item>
              <Descriptions.Item label="慢性病标签">{selected.chronicTags || '无'}</Descriptions.Item>
            </Descriptions>
            <Button type="link" size="small" onClick={() => setSelected(null)}>
              ← 返回列表
            </Button>
          </>
        ) : (
          <Table
            rowKey="id"
            size="middle"
            dataSource={list}
            columns={columns}
            pagination={{ pageSize: 10 }}
            onRow={(p) => ({ onDoubleClick: () => setSelected(p) })}
          />
        )}
      </Card>

      <Modal
        title="新建患者档案"
        open={open}
        onCancel={() => setOpen(false)}
        onOk={() => form.submit()}
        confirmLoading={saving}
        okText="保存"
      >
        <Form form={form} layout="vertical" onFinish={onCreate} initialValues={{ gender: '男' }}>
          <Form.Item name="name" label="姓名" rules={[{ required: true, message: '请输入姓名' }]}>
            <Input placeholder="患者姓名" maxLength={50} />
          </Form.Item>
          <Form.Item name="gender" label="性别" rules={[{ required: true, message: '请选择性别' }]}>
            <Radio.Group>
              <Radio value="男">男</Radio>
              <Radio value="女">女</Radio>
            </Radio.Group>
          </Form.Item>
          <Form.Item name="dob" label="出生日期">
            <Input type="date" />
          </Form.Item>
          <Form.Item
            name="phone"
            label="手机号"
            rules={[
              { required: true, message: '请输入手机号' },
              { pattern: /^1\d{10}$/, message: '手机号格式不正确' },
            ]}
          >
            <Input placeholder="11 位手机号" maxLength={11} />
          </Form.Item>
          <Form.Item name="allergies" label="过敏史">
            <Input.TextArea rows={2} placeholder="药物/食物过敏史" maxLength={500} />
          </Form.Item>
          <Form.Item name="history" label="基础疾病">
            <Input.TextArea rows={2} placeholder="既往病史" maxLength={2000} />
          </Form.Item>
          <Form.Item name="chronicTags" label="慢性病标签">
            <Input placeholder="如：高血压、糖尿病（逗号分隔）" maxLength={200} />
          </Form.Item>
        </Form>
      </Modal>
    </div>
  )
}