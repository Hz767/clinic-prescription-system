import { useEffect, useState } from 'react'
import {
  Button, Card, Form, Input, InputNumber, Modal, Popconfirm, Radio, Space, Table, Tabs, Tag, message,
} from 'antd'
import { getHistory, review, dispense, voidPrescription } from '../api/prescriptions'
import type { PrescriptionHistory } from '../api/prescriptions'
import { getPrescription } from '../api/prescriptions'
import { charge, getPayments, refund } from '../api/billing'
import type { PaymentRecord } from '../api/billing'
import dayjs from 'dayjs'

// 后端时间戳为 UTC（ISO 带 Z），统一转本地时区展示，避免比实际时间早 8 小时
const fmtTime = (v: string | null | undefined) => (v ? dayjs(v).format('YYYY-MM-DD HH:mm') : '—')

// 处方状态：Draft=0 Saved=1 Paid=2 Voided=3 Reviewed=4 Dispensed=5
const STATUS = {
  0: { text: '草稿', color: 'default' },
  1: { text: '待审核', color: 'orange' },
  4: { text: '待收费', color: 'blue' },
  2: { text: '已收费', color: 'green' },
  5: { text: '已发药', color: 'cyan' },
  3: { text: '已作废', color: 'default' },
} as Record<number, { text: string; color: string }>

export default function BillingPage() {
  const [tab, setTab] = useState('charge')
  const [list, setList] = useState<PrescriptionHistory[]>([])
  const [loading, setLoading] = useState(false)
  const [keyword, setKeyword] = useState('')
  const [payments, setPayments] = useState<PaymentRecord[]>([])
  const [payLoading, setPayLoading] = useState(false)

  // 收费弹窗
  const [chargeRx, setChargeRx] = useState<PrescriptionHistory | null>(null)
  const [charging, setCharging] = useState(false)
  const [chargeForm] = Form.useForm()

  // 作废弹窗（草稿/待审核/待收费处方）
  const [voidRx, setVoidRx] = useState<PrescriptionHistory | null>(null)
  const [voidReason, setVoidReason] = useState('')
  const [voiding, setVoiding] = useState(false)

  const loadList = async (kw?: string) => {
    setLoading(true)
    try {
      setList(await getHistory(kw))
    } finally {
      setLoading(false)
    }
  }

  const loadPayments = async () => {
    setPayLoading(true)
    try {
      setPayments(await getPayments())
    } finally {
      setPayLoading(false)
    }
  }

  useEffect(() => {
    void loadList()
  }, [])

  // 打开收费弹窗时拉取处方金额
  const openCharge = async (row: PrescriptionHistory) => {
    const rx = await getPrescription(row.id)
    chargeForm.setFieldsValue({ method: 0, amount: rx?.totalAmount ?? row.totalAmount, posSerialNo: undefined })
    setChargeRx(row)
  }

  const onCharge = async (values: any) => {
    if (!chargeRx) return
    setCharging(true)
    try {
      await charge(chargeRx.id, {
        method: values.method,
        amount: values.amount,
        posSerialNo: values.method === 1 ? values.posSerialNo : null,
      })
      setChargeRx(null)
      void message.success('收费成功')
      await loadList(keyword)
      await loadPayments()
    } catch (e: any) {
      void message.error(e?.response?.data?.message || '收费失败')
    } finally {
      setCharging(false)
    }
  }

  const onReview = async (row: PrescriptionHistory) => {
    try {
      await review(row.id)
      void message.success(`处方 ${row.noYearSeq} 审核通过，可收费`)
      await loadList(keyword)
    } catch (e: any) {
      void message.error(e?.response?.data?.message || '审核失败')
    }
  }

  const onDispense = async (row: PrescriptionHistory) => {
    try {
      await dispense(row.id)
      void message.success(`处方 ${row.noYearSeq} 已发药（库存已扣减）`)
      await loadList(keyword)
    } catch (e: any) {
      void message.error(e?.response?.data?.message || '发药失败')
    }
  }

  const onRefund = async (row: PrescriptionHistory) => {
    try {
      await refund(row.id)
      void message.success('退费成功，库存已恢复')
      await loadList(keyword)
      await loadPayments()
    } catch (e: any) {
      void message.error(e?.response?.data?.message || '退费失败')
    }
  }

  // 作废：内核在同一事务内回退库存、冲正已收费流水并记审计日志
  const onVoid = async () => {
    if (!voidRx) return
    if (!voidReason.trim()) {
      void message.warning('请填写作废原因')
      return
    }
    setVoiding(true)
    try {
      await voidPrescription(voidRx.id, voidReason.trim())
      void message.success(`处方 ${voidRx.noYearSeq} 已作废`)
      setVoidRx(null)
      setVoidReason('')
      await loadList(keyword)
      await loadPayments()
    } catch (e: any) {
      void message.error(e?.response?.data?.message || '作废失败')
    } finally {
      setVoiding(false)
    }
  }

  const onSearch = async (value: string) => {
    setKeyword(value)
    await loadList(value.trim() || undefined)
  }

  const columns: any[] = [
    { title: '处方号', dataIndex: 'noYearSeq', width: 130 },
    { title: '患者', dataIndex: 'patientName', width: 100 },
    {
      title: '状态', dataIndex: 'status', width: 90,
      render: (s: number) => <Tag color={(STATUS[s] ?? { color: 'default' }).color}>{(STATUS[s] ?? { text: s }).text}</Tag>,
    },
    { title: '医师', dataIndex: 'doctorName', width: 90 },
    { title: '诊断', dataIndex: 'diagnosisText', ellipsis: true },
    { title: '金额', dataIndex: 'totalAmount', width: 100, render: (v: number) => <b>¥{v}</b> },
    { title: '时间', dataIndex: 'createdAt', width: 160, render: (v: string) => fmtTime(v) },
    {
      title: '操作', width: 240,
      render: (_: any, row: PrescriptionHistory) => (
        <Space>
          {row.status === 1 && (
            <Button size="small" type="primary" onClick={() => onReview(row)}>审核</Button>
          )}
          {row.status === 4 && (
            <Button size="small" type="primary" onClick={() => openCharge(row)}>收费</Button>
          )}
          {row.status === 2 && (
            <>
              <Button size="small" type="primary" ghost onClick={() => onDispense(row)}>发药</Button>
              <Popconfirm title="确认退费？将冲正流水并恢复库存" onConfirm={() => onRefund(row)}>
                <Button size="small" danger>退费</Button>
              </Popconfirm>
            </>
          )}
          {(row.status === 0 || row.status === 1 || row.status === 4) && (
            <Button size="small" danger onClick={() => { setVoidRx(row); setVoidReason('') }}>
              作废
            </Button>
          )}
          {(row.status === 3 || row.status === 5) && <span style={{ color: '#bbb' }}>—</span>}
        </Space>
      ),
    },
  ]

  const paymentColumns: any[] = [
    { title: '流水号', dataIndex: 'id', width: 80 },
    { title: '处方号', dataIndex: 'prescriptionNo', width: 130 },
    { title: '患者', dataIndex: 'patientName', width: 100 },
    { title: '方式', dataIndex: 'methodText', width: 80, render: (v: string, r: PaymentRecord) => <Tag color={r.isReversal ? 'red' : 'blue'}>{r.isReversal ? `${v}(退)` : v}</Tag> },
    { title: '金额', dataIndex: 'amount', width: 100, render: (v: number, r: PaymentRecord) => <b style={{ color: r.isReversal ? '#cf1322' : undefined }}>¥{v}</b> },
    { title: '时间', dataIndex: 'occurredAt', width: 170, render: (v: string) => fmtTime(v) },
    { title: '备注', dataIndex: 'note', ellipsis: true },
  ]

  return (
    <Card title="收费结算" loading={loading}>
      <Tabs
        activeKey={tab}
        onChange={(k) => { setTab(k); if (k === 'payments') void loadPayments() }}
        items={[
          {
            key: 'charge', label: '处方结算',
            children: (
              <>
                <Input.Search
                  placeholder="按患者/处方号搜索" allowClear style={{ width: 280, marginBottom: 12 }}
                  onSearch={onSearch}
                />
                <Table rowKey="id" size="middle" dataSource={list} columns={columns} pagination={{ pageSize: 10 }} />
              </>
            ),
          },
          {
            key: 'payments', label: `收费流水（${payments.length}）`,
            children: <Table rowKey="id" size="middle" loading={payLoading} dataSource={payments} columns={paymentColumns} pagination={{ pageSize: 10 }} />,
          },
        ]}
      />

      <Modal
        title={`收费 · ${chargeRx?.noYearSeq ?? ''}`} open={!!chargeRx}
        onOk={() => chargeForm.submit()} onCancel={() => setChargeRx(null)} confirmLoading={charging} okText="确认收费"
        destroyOnClose width={420}
      >
        <Form form={chargeForm} layout="vertical" onFinish={onCharge}>
          <Form.Item name="method" label="收费方式" rules={[{ required: true }]}>
            <Radio.Group options={[{ label: '现金', value: 0 }, { label: 'POS', value: 1 }]} />
          </Form.Item>
          <Form.Item name="amount" label="实收金额" rules={[{ required: true, message: '请输入金额' }]}>
            <InputNumber min={0} precision={2} style={{ width: '100%' }} />
          </Form.Item>
          <Form.Item noStyle shouldUpdate={(p, n) => p.method !== n.method}>
            {({ getFieldValue }) =>
              getFieldValue('method') === 1 ? (
                <Form.Item name="posSerialNo" label="POS 终端流水号" rules={[{ required: true, message: '请输入POS流水号' }]}>
                  <Input placeholder="POS 小票流水号" />
                </Form.Item>
              ) : null
            }
          </Form.Item>
        </Form>
      </Modal>

      <Modal
        title={`作废处方 · ${voidRx?.noYearSeq ?? ''}`}
        open={!!voidRx}
        onOk={onVoid}
        onCancel={() => { setVoidRx(null); setVoidReason('') }}
        confirmLoading={voiding}
        okText="确认作废"
        okButtonProps={{ danger: true }}
        destroyOnClose
        width={440}
      >
        <p style={{ marginTop: 0, color: '#8c8c8c' }}>
          作废后不可恢复；已收费/已发药的处方作废会自动冲正收款并回退库存。
        </p>
        <Input.TextArea
          rows={3}
          placeholder="作废原因（必填）"
          value={voidReason}
          onChange={(e) => setVoidReason(e.target.value)}
          maxLength={200}
        />
      </Modal>
    </Card>
  )
}