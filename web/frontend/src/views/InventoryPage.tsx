import { useEffect, useState } from 'react'
import {
  Button, Card, DatePicker, Drawer, Form, Input, InputNumber, Modal, Select,
  Space, Table, Tabs, Tag, message,
} from 'antd'
import dayjs, { Dayjs } from 'dayjs'
import { getDrugs } from '../api/drugs'
import type { Drug } from '../api/drugs'
import {
  getExpiryAlerts, getStockBatches, getStockInHistory, getStockSummary, stockIn,
  type DrugStockSummary, type ExpiryAlert, type StockBatch, type StockInRecord,
} from '../api/inventory'

export default function InventoryPage() {
  const [summary, setSummary] = useState<DrugStockSummary[]>([])
  const [expiry, setExpiry] = useState<ExpiryAlert[]>([])
  const [stockInRecords, setStockInRecords] = useState<StockInRecord[]>([])
  const [drugs, setDrugs] = useState<Drug[]>([])
  const [loading, setLoading] = useState(false)
  const [inModal, setInModal] = useState(false)
  const [inSaving, setInSaving] = useState(false)
  const [batchDrug, setBatchDrug] = useState<DrugStockSummary | null>(null)
  const [batches, setBatches] = useState<StockBatch[]>([])
  const [batchLoading, setBatchLoading] = useState(false)
  const [inForm] = Form.useForm()

  const loadAll = async () => {
    setLoading(true)
    try {
      const [s, e, r] = await Promise.all([
        getStockSummary(),
        getExpiryAlerts(),
        getStockInHistory(),
      ])
      setSummary(s)
      setExpiry(e)
      setStockInRecords(r)
    } finally {
      setLoading(false)
    }
  }

  useEffect(() => {
    void loadAll()
    getDrugs().then(setDrugs).catch(() => undefined)
  }, [])

  const openBatches = async (row: DrugStockSummary) => {
    setBatchDrug(row)
    setBatchLoading(true)
    try {
      setBatches(await getStockBatches(row.drugId))
    } finally {
      setBatchLoading(false)
    }
  }

  const onStockIn = async (values: any) => {
    setInSaving(true)
    try {
      await stockIn({
        drugId: values.drugId,
        batchNo: values.batchNo.trim(),
        expiryDate: values.expiryDate.format('YYYY-MM-DD'),
        qty: values.qty,
        costPrice: values.costPrice ?? 0,
        supplier: values.supplier?.trim() || null,
      })
      setInModal(false)
      inForm.resetFields()
      void message.success('入库成功')
      await loadAll()
    } catch (e: any) {
      void message.error(e?.response?.data?.message || '入库失败')
    } finally {
      setInSaving(false)
    }
  }

  const summaryColumns = [
    { title: '药品名称', dataIndex: 'drugName' },
    { title: '规格', dataIndex: 'spec' },
    { title: '单位', dataIndex: 'unit', width: 70 },
    { title: '库存总量', dataIndex: 'totalQty', width: 90, render: (v: number) => <b>{v}</b> },
    { title: '批次数', dataIndex: 'batchCount', width: 70 },
    {
      title: '最早效期', dataIndex: 'earliestExpiry', width: 110,
      render: (v: string | null) => v && dayjs(v).isBefore(dayjs().add(90, 'day'))
        ? <Tag color="orange">{v}</Tag>
        : (v || '—'),
    },
    { title: '零售价', dataIndex: 'retailPrice', width: 90, render: (v: number | null) => (v == null ? '—' : `¥${v}`) },
    {
      title: '状态', dataIndex: 'isLowStock', width: 100,
      render: (v: boolean) => v ? <Tag color="red">低库存</Tag> : <Tag color="green">正常</Tag>,
    },
    {
      title: '操作', width: 150,
      render: (_: any, row: DrugStockSummary) => (
        <Space>
          <Button size="small" type="primary" onClick={() => { inForm.setFieldsValue({ drugId: row.drugId }); setInModal(true) }}>
            入库
          </Button>
          <Button size="small" onClick={() => openBatches(row)}>批次</Button>
        </Space>
      ),
    },
  ]

  const expiryColumns = [
    { title: '药品名称', dataIndex: 'drugName' },
    { title: '批号', dataIndex: 'batchNo', width: 140 },
    { title: '效期', dataIndex: 'expiryDate', width: 110 },
    {
      title: '剩余天数', dataIndex: 'daysRemaining', width: 100,
      render: (v: number) => <Tag color={v <= 30 ? 'red' : v <= 90 ? 'orange' : 'green'}>{v} 天</Tag>,
    },
    { title: '库存', dataIndex: 'qtyRemaining', width: 90 },
  ]

  const stockInColumns: any[] = [
    { title: '时间', dataIndex: 'receivedAt', width: 170, render: (v: string) => (v ? dayjs(v).format('YYYY-MM-DD HH:mm') : '—') },
    { title: '药品', dataIndex: 'drugName' },
    { title: '批号', dataIndex: 'batchNo', width: 130 },
    { title: '效期', dataIndex: 'expiryDate', width: 110 },
    { title: '数量', dataIndex: 'qty', width: 80 },
    { title: '进价', dataIndex: 'costPrice', width: 90, render: (v: number) => `¥${v}` },
    { title: '供应商', dataIndex: 'supplier', render: (v: string | null) => v || '—' },
  ]

  const batchColumns = [
    { title: '批号', dataIndex: 'batchNo' },
    { title: '效期', dataIndex: 'expiryDate', width: 120 },
    { title: '剩余', dataIndex: 'qtyRemaining', width: 90, render: (v: number) => <b>{v}</b> },
    { title: '进价', dataIndex: 'costPrice', width: 90, render: (v: number) => `¥${v}` },
    { title: '供应商', dataIndex: 'supplier', render: (v: string | null) => v || '—' },
    { title: '入库时间', dataIndex: 'receivedAt', width: 170, render: (v: string) => (v ? dayjs(v).format('YYYY-MM-DD HH:mm') : '—') },
  ]

  return (
    <Card title="库存管理" loading={loading}>
      <Tabs
        items={[
          {
            key: 'summary', label: `库存总览（${summary.length}）`,
            children: (
              <Table
                rowKey="drugId" size="middle" dataSource={summary} columns={summaryColumns}
                pagination={{ pageSize: 12, showTotal: (t) => `共 ${t} 种` }}
              />
            ),
          },
          {
            key: 'expiry', label: `效期预警（${expiry.length}）`,
            children: <Table rowKey={(r) => `${r.drugId}-${r.batchNo}`} size="middle" dataSource={expiry} columns={expiryColumns} pagination={false} />,
          },
          {
            key: 'records', label: `入库记录（${stockInRecords.length}）`,
            children: <Table rowKey="id" size="middle" dataSource={stockInRecords} columns={stockInColumns} pagination={{ pageSize: 10 }} />,
          },
        ]}
      />

      <Modal title="药品入库" open={inModal} onOk={() => inForm.submit()} onCancel={() => setInModal(false)} confirmLoading={inSaving} okText="入库" destroyOnClose>
        <Form form={inForm} layout="vertical" onFinish={onStockIn} initialValues={{ qty: 1, costPrice: 0 }}>
          <Form.Item name="drugId" label="药品" rules={[{ required: true, message: '请选择药品' }]}>
            <Select
              showSearch placeholder="选择药品"
              optionFilterProp="label"
              options={drugs.map((d) => ({ label: `${d.genericNameCn}（${d.spec || '无规格'}）`, value: d.id }))}
            />
          </Form.Item>
          <Form.Item name="batchNo" label="批号" rules={[{ required: true, message: '请输入批号' }]}>
            <Input placeholder="如 20260901" />
          </Form.Item>
          <Form.Item name="expiryDate" label="有效期" rules={[{ required: true, message: '请选择有效期' }]}>
            <DatePicker style={{ width: '100%' }} disabledDate={(d: Dayjs) => dayjs(d).isBefore(dayjs(), 'day')} />
          </Form.Item>
          <Space size="large">
            <Form.Item name="qty" label="数量" rules={[{ required: true, message: '请输入数量' }]}>
              <InputNumber min={1} precision={0} />
            </Form.Item>
            <Form.Item name="costPrice" label="进价（元）">
              <InputNumber min={0} precision={2} style={{ width: 160 }} />
            </Form.Item>
          </Space>
          <Form.Item name="supplier" label="供应商">
            <Input placeholder="可留空" />
          </Form.Item>
        </Form>
      </Modal>

      <Drawer title={`${batchDrug?.drugName ?? ''} · 库存批次`} open={!!batchDrug} onClose={() => setBatchDrug(null)} width={640}>
        <Table rowKey="id" size="middle" loading={batchLoading} dataSource={batches} columns={batchColumns} pagination={false} />
      </Drawer>
    </Card>
  )
}