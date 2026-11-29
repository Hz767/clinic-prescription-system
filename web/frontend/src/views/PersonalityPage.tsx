import { useEffect, useState } from 'react'
import {
  Button, Card, Col, Form, Input, InputNumber, Modal, Popconfirm, Row,
  Select, Space, Table, Tabs, Tag, message,
} from 'antd'
import { DeleteOutlined, PlusOutlined } from '@ant-design/icons'
import { getDrugs } from '../api/drugs'
import type { Drug } from '../api/drugs'
import { getPersonality, savePersonality, DEFAULT_PERSONALITY } from '../api/personality'
import type { Personality, DrugPackage, DrugPackageItem, PrescriptionTemplate } from '../api/personality'

export default function PersonalityPage() {
  const [p, setP] = useState<Personality>(structuredClone(DEFAULT_PERSONALITY))
  const [loading, setLoading] = useState(true)
  const [saving, setSaving] = useState(false)
  const [drugs, setDrugs] = useState<Drug[]>([])
  const [addItem, setAddItem] = useState<{ kind: 'package' | 'template'; index: number } | null>(null)
  const [itemForm] = Form.useForm()

  useEffect(() => {
    getPersonality().then((d) => setP({ ...DEFAULT_PERSONALITY, ...d, defaults: { ...DEFAULT_PERSONALITY.defaults, ...d.defaults } }))
      .finally(() => setLoading(false))
    getDrugs().then(setDrugs).catch(() => undefined)
  }, [])

  const setDefaults = (patch: Partial<Personality['defaults']>) =>
    setP((s) => ({ ...s, defaults: { ...s.defaults, ...patch } }))

  const save = async () => {
    setSaving(true)
    try {
      await savePersonality(p)
      void message.success('个性化设置已保存，后续开方自动生效')
    } catch (e: any) {
      void message.error(e?.response?.data?.message || '保存失败')
    } finally {
      setSaving(false)
    }
  }

  // 快捷词列表
  const quickListEditor = (
    key: 'commonChiefComplaints' | 'commonDiagnoses',
    values: string[],
    placeholder: string,
  ) => (
    <div>
      <Space.Compact style={{ width: '100%' }}>
        <Input
          placeholder={placeholder}
          onPressEnter={(e) => {
            const v = (e.target as HTMLInputElement).value.trim()
            if (!v || values.includes(v)) return
            setP((s) => ({ ...s, [key]: [...values, v] }))
            ;(e.target as HTMLInputElement).value = ''
          }}
        />
        <Button icon={<PlusOutlined />} onClick={(e) => {
          const input = (e.currentTarget.closest('.ant-space-compact') as HTMLElement)?.querySelector('input')
          const v = input?.value.trim() || ''
          if (!v || values.includes(v)) return
          setP((s) => ({ ...s, [key]: [...values, v] }))
          if (input) input.value = ''
        }}>添加</Button>
      </Space.Compact>
      <div style={{ marginTop: 10, display: 'flex', flexWrap: 'wrap', gap: 8 }}>
        {values.map((v) => (
          <Tag
            key={v} closable onClose={() => setP((s) => ({ ...s, [key]: values.filter((x) => x !== v) }))}
            style={{ padding: '3px 8px' }}
          >
            {v}
          </Tag>
        ))}
        {values.length === 0 && <span style={{ color: '#999' }}>暂无，在上方输入后回车添加</span>}
      </div>
    </div>
  )

  // 套餐/模板 明细项表单
  const itemColumns: any[] = [
    { title: '药品', dataIndex: 'drugName', ellipsis: true },
    { title: '用量', dataIndex: 'dose', width: 70 },
    { title: '单位', dataIndex: 'doseUnit', width: 70 },
    { title: '频次', dataIndex: 'frequency', width: 90 },
    { title: '途径', dataIndex: 'route', width: 70 },
    { title: '天数', dataIndex: 'durationDays', width: 60 },
    { title: '数量', dataIndex: 'qty', width: 70 },
    {
      title: '操作', width: 60,
      render: (_: any, __: any, i: number) => (
        <Button danger type="text" icon={<DeleteOutlined />} onClick={() => {
          if (!addItem) return
          const arr = addItem.kind === 'package' ? p.drugPackages[addItem.index].items : p.templates[addItem.index].items
          arr.splice(i, 1)
          setP({ ...p })
        }} />
      ),
    },
  ]

  const addItemOk = async () => {
    if (!addItem) return
    const v = await itemForm.validateFields()
    const drug = drugs.find((d) => d.id === v.drugId)
    const item: DrugPackageItem = {
      drugId: v.drugId, drugName: drug?.genericNameCn ?? '', spec: drug?.spec ?? '',
      dose: v.dose, doseUnit: v.doseUnit, frequency: v.frequency, route: v.route,
      durationDays: v.durationDays, qty: v.qty, packQuantity: 1, unitPrice: 0,
    }
    const target = addItem.kind === 'package' ? p.drugPackages[addItem.index] : p.templates[addItem.index]
    target.items.push(item)
    setP({ ...p })
    setAddItem(null)
    itemForm.resetFields()
  }

  const packageCard = (pk: DrugPackage, index: number) => (
    <Card
      key={index} size="small" style={{ marginBottom: 12 }}
      title={pk.name}
      extra={
        <Popconfirm title="删除该套餐？" onConfirm={() => {
          p.drugPackages.splice(index, 1); setP({ ...p })
        }}>
          <Button type="text" danger icon={<DeleteOutlined />} />
        </Popconfirm>
      }
    >
      <Table
        size="small" rowKey={(_, i) => String(i)} dataSource={pk.items} columns={itemColumns}
        pagination={false} locale={{ emptyText: '暂无药品' }}
        footer={() => <Button size="small" icon={<PlusOutlined />} onClick={() => { setAddItem({ kind: 'package', index }); itemForm.setFieldsValue({ doseUnit: p.defaults.defaultDoseUnit, frequency: p.defaults.defaultFrequency, route: p.defaults.defaultRoute, durationDays: p.defaults.defaultDurationDays, qty: p.defaults.defaultQty }) }}>添加药品</Button>}
      />
    </Card>
  )

  const templateCard = (tp: PrescriptionTemplate, index: number) => (
    <Card
      key={index} size="small" style={{ marginBottom: 12 }}
      title={<Input defaultValue={tp.name} style={{ width: 200 }} onBlur={(e) => { tp.name = e.target.value; setP({ ...p }) }} />}
      extra={
        <Space>
          <span style={{ color: '#888', fontSize: 12 }}>
            {tp.prescriptionType === 1 ? '急诊' : tp.prescriptionType === 2 ? '儿科' : '普通'} · {tp.diagnosisText}
          </span>
          <Popconfirm title="删除该模板？" onConfirm={() => { p.templates.splice(index, 1); setP({ ...p }) }}>
            <Button type="text" danger icon={<DeleteOutlined />} />
          </Popconfirm>
        </Space>
      }
    >
      <Table
        size="small" rowKey={(_, i) => String(i)} dataSource={tp.items} columns={itemColumns}
        pagination={false} locale={{ emptyText: '暂无药品' }}
        footer={() => <Button size="small" icon={<PlusOutlined />} onClick={() => { setAddItem({ kind: 'template', index }); itemForm.setFieldsValue({ doseUnit: p.defaults.defaultDoseUnit, frequency: p.defaults.defaultFrequency, route: p.defaults.defaultRoute, durationDays: p.defaults.defaultDurationDays, qty: p.defaults.defaultQty }) }}>添加药品</Button>}
      />
    </Card>
  )

  return (
    <Card
      title="医生个性化" loading={loading}
      extra={<Button type="primary" loading={saving} onClick={save}>保存全部设置</Button>}
    >
      <Tabs
        items={[
          {
            key: 'defaults', label: '默认用药',
            children: (
              <Row gutter={16}>
                <Col span={8}>
                  <Card size="small" title="新建药品行的默认值（开方时自动预填）">
                    <Form layout="vertical">
                      <Form.Item label="默认频次"><Input value={p.defaults.defaultFrequency} onChange={(e) => setDefaults({ defaultFrequency: e.target.value })} /></Form.Item>
                      <Form.Item label="默认途径"><Input value={p.defaults.defaultRoute} onChange={(e) => setDefaults({ defaultRoute: e.target.value })} /></Form.Item>
                      <Form.Item label="默认单次剂量"><InputNumber value={p.defaults.defaultDose} min={0.1} onChange={(v) => setDefaults({ defaultDose: v ?? 1 })} style={{ width: '100%' }} /></Form.Item>
                      <Form.Item label="默认剂量单位"><Input value={p.defaults.defaultDoseUnit} onChange={(e) => setDefaults({ defaultDoseUnit: e.target.value })} /></Form.Item>
                      <Row gutter={12}>
                        <Col span={12}><Form.Item label="默认天数"><InputNumber value={p.defaults.defaultDurationDays} min={1} onChange={(v) => setDefaults({ defaultDurationDays: v ?? 3 })} style={{ width: '100%' }} /></Form.Item></Col>
                        <Col span={12}><Form.Item label="默认数量"><InputNumber value={p.defaults.defaultQty} min={1} onChange={(v) => setDefaults({ defaultQty: v ?? 9 })} style={{ width: '100%' }} /></Form.Item></Col>
                      </Row>
                    </Form>
                  </Card>
                </Col>
                <Col span={16}>
                  <Card size="small" title="快捷词库（选中可一键填入）">
                    <h4>常用主诉</h4>
                    {quickListEditor('commonChiefComplaints', p.commonChiefComplaints, '输入主诉，如：发热伴咳嗽3天')}
                    <h4 style={{ marginTop: 18 }}>常用诊断</h4>
                    {quickListEditor('commonDiagnoses', p.commonDiagnoses, '输入诊断，如：上呼吸道感染')}
                  </Card>
                </Col>
              </Row>
            ),
          },
          {
            key: 'packages', label: `常用药品套餐（${p.drugPackages.length}）`,
            children: (
              <div>
                {p.drugPackages.map((pk, i) => packageCard(pk, i))}
                <Button
                  icon={<PlusOutlined />}
                  onClick={() => {
                    const name = prompt('请输入套餐名称')
                    if (name?.trim()) { p.drugPackages.push({ name: name.trim(), items: [] }); setP({ ...p }) }
                  }}
                >新建套餐</Button>
              </div>
            ),
          },
          {
            key: 'templates', label: `常用处方模板（${p.templates.length}）`,
            children: (
              <div>
                {p.templates.map((tp, i) => templateCard(tp, i))}
                <Button
                  icon={<PlusOutlined />}
                  onClick={() => {
                    const name = prompt('请输入模板名称')
                    if (name?.trim()) { p.templates.push({ name: name.trim(), diagnosisText: '', prescriptionType: 0, items: [] }); setP({ ...p }) }
                  }}
                >新建模板</Button>
              </div>
            ),
          },
        ]}
      />

      <Modal title="添加药品明细" open={!!addItem} onOk={addItemOk} onCancel={() => setAddItem(null)} okText="添加" destroyOnClose>
        <Form form={itemForm} layout="vertical" initialValues={{ dose: 1, doseUnit: '片', frequency: '每日三次', route: '口服', durationDays: 3, qty: 9 }}>
          <Form.Item name="drugId" label="药品" rules={[{ required: true, message: '请选择药品' }]}>
            <Select showSearch optionFilterProp="label" placeholder="选择药品"
              options={drugs.map((d) => ({ label: `${d.genericNameCn}（${d.spec || '无规格'}）`, value: d.id }))} />
          </Form.Item>
          <Row gutter={12}>
            <Col span={6}><Form.Item name="dose" label="剂量"><InputNumber min={0.1} style={{ width: '100%' }} /></Form.Item></Col>
            <Col span={6}><Form.Item name="doseUnit" label="单位"><Input /></Form.Item></Col>
            <Col span={6}><Form.Item name="frequency" label="频次"><Input /></Form.Item></Col>
            <Col span={6}><Form.Item name="route" label="途径"><Input /></Form.Item></Col>
          </Row>
          <Row gutter={12}>
            <Col span={8}><Form.Item name="durationDays" label="天数"><InputNumber min={1} style={{ width: '100%' }} /></Form.Item></Col>
            <Col span={8}><Form.Item name="qty" label="数量"><InputNumber min={1} style={{ width: '100%' }} /></Form.Item></Col>
          </Row>
        </Form>
      </Modal>
    </Card>
  )
}