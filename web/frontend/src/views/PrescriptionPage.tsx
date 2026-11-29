import { useEffect, useState } from 'react'
import {
  Alert,
  AutoComplete,
  Button,
  Card,
  Col,
  Input,
  InputNumber,
  Row,
  Select,
  Space,
  Table,
  Tag,
  Typography,
  message,
} from 'antd'
import { DeleteOutlined, PlusOutlined, SaveOutlined, FilePdfOutlined } from '@ant-design/icons'
import type { Drug } from '../api/drugs'
import { getDrugs } from '../api/drugs'
import type { Prescription, PrescriptionHistory, PrescriptionItem } from '../api/prescriptions'
import {
  addItem,
  createPrescription,
  fetchPdfBlob,
  generatePdf,
  getBlockers,
  getHistory,
  getPrescription,
  removeItem,
  savePrescription,
} from '../api/prescriptions'
import type { Patient as PatientDto } from '../api/patients'
import { searchPatients } from '../api/patients'
import { getPersonality, savePersonality, DEFAULT_PERSONALITY } from '../api/personality'
import type { Personality, PrescriptionTemplate } from '../api/personality'

const TYPE_LABEL: Record<number, string> = { 0: '普通', 1: '急诊', 2: '儿科' }

export default function PrescriptionPage() {
  // ── 患者选择（联想搜索, 300ms 防抖）──
  const [ptName, setPtName] = useState('')
  const [ptOpts, setPtOpts] = useState<{ value: string; label: string; patient: PatientDto }[]>([])
  const [patient, setPatient] = useState<PatientDto | null>(null)

  // ── 病历区 ──
  const [chief, setChief] = useState('')
  const [diagnosis, setDiagnosis] = useState('')
  const [rxType, setRxType] = useState(0)

  // ── 本次就诊体征（实时变量）与诊疗费 ──
  const [weight, setWeight] = useState<number | null>(null)
  const [temperature, setTemperature] = useState<number | null>(null)
  const [systolic, setSystolic] = useState<number | null>(null)
  const [diastolic, setDiastolic] = useState<number | null>(null)
  const [heartRate, setHeartRate] = useState<number | null>(null)
  const [fee, setFee] = useState<number>(0)

  // ── 当前处方草稿 ──
  const [rx, setRx] = useState<Prescription | null>(null)
  const [blockers, setBlockers] = useState<string[]>([])
  const [overrideReason, setOverrideReason] = useState('')
  const [showBlockers, setShowBlockers] = useState(false)
  const [saving, setSaving] = useState(false)

  // ── 加药表单 ──
  const [drugs, setDrugs] = useState<Drug[]>([])
  const [selDrugId, setSelDrugId] = useState<number | undefined>(undefined)
  const [dose, setDose] = useState(1)
  const [doseUnit, setDoseUnit] = useState('mg')
  const [frequency, setFrequency] = useState('每日3次')
  const [route, setRoute] = useState('口服')
  const [durationDays, setDurationDays] = useState(7)
  const [qty, setQty] = useState(1)

  // ── 历史处方 ──
  const [history, setHistory] = useState<PrescriptionHistory[]>([])

  // ── 医生个性化（默认用药 / 快捷词 / 处方模板） ──
  const [personality, setPersonality] = useState<Personality>(DEFAULT_PERSONALITY)

  // 显示金额：保存后的 totalAmount（已含诊疗费）；草稿期用「明细小计 + 诊疗费」实时求和
  const shownDrugSum = rx ? (rx.items || []).reduce((s, i) => s + (i.subtotal || 0), 0) : 0
  const shownFee = rx ? rx.consultationFee ?? 0 : 0
  const shownTotal = rx ? (rx.totalAmount > 0 ? rx.totalAmount : shownDrugSum + shownFee) : 0

  const refreshRx = async (id: number) => {
    const latest = await getPrescription(id)
    setRx(latest)
    if (latest) setBlockers(await getBlockers(latest.id))
  }

  useEffect(() => {
    getDrugs().then(setDrugs).catch(() => undefined)
    getHistory().then(setHistory).catch(() => undefined)
    getPersonality().then((pd) => {
      setPersonality({
        ...DEFAULT_PERSONALITY,
        ...pd,
        defaults: { ...DEFAULT_PERSONALITY.defaults, ...pd?.defaults },
      })
      const d = pd?.defaults
      if (d) {
        setDose(d.defaultDose)
        setDoseUnit(d.defaultDoseUnit)
        setFrequency(d.defaultFrequency)
        setRoute(d.defaultRoute)
        setDurationDays(d.defaultDurationDays)
        setQty(d.defaultQty)
      }
    }).catch(() => undefined)
  }, [])

  // ── 患者联想搜索 ──
  let debounceTimer: ReturnType<typeof setTimeout>
  const onPtSearch = (value: string) => {
    setPtName(value)
    setPatient(null)
    clearTimeout(debounceTimer)
    if (!value.trim()) {
      setPtOpts([])
      return
    }
    debounceTimer = setTimeout(async () => {
      try {
        const ps = await searchPatients(value.trim())
        setPtOpts(ps.map((p) => ({ value: `${p.name} ${p.gender} ${p.phone}`, label: `${p.name}（${p.gender}·${p.phone}）`, patient: p })))
      } catch {
        setPtOpts([])
      }
    }, 300)
  }

  const onCreate = async () => {
    if (!patient) {
      void message.warning('请先选择患者')
      return
    }
    if (!diagnosis.trim()) {
      void message.warning('请填写临床诊断')
      return
    }
    if (systolic != null && diastolic != null && systolic <= diastolic) {
      void message.warning('收缩压必须大于舒张压')
      return
    }
    if (fee < 0 || fee > 10000) {
      void message.warning('诊疗费应在 0~10000 元之间')
      return
    }
    try {
      const created = await createPrescription({
        patientId: patient.id,
        chiefComplaint: chief.trim() || null,
        diagnosisText: diagnosis.trim(),
        prescriptionType: rxType,
        consultationFee: Number(fee.toFixed(2)),
        weight,
        temperature,
        systolicBP: systolic,
        diastolicBP: diastolic,
        heartRate,
      })
      setRx(created)
      void message.success('处方已创建，请添加药品')
    } catch (e: any) {
      void message.error(e?.response?.data?.message || '创建处方失败')
    }
  }

  const onAddItem = async () => {
    if (!rx) {
      void message.warning('请先创建处方')
      return
    }
    if (!selDrugId) {
      void message.warning('请选择药品')
      return
    }
    try {
      await addItem(rx.id, {
        drugId: selDrugId,
        dose,
        doseUnit,
        frequency,
        route,
        durationDays,
        qty,
      })
      await refreshRx(rx.id)
    } catch (e: any) {
      void message.error(e?.response?.data?.message || '添加药品失败')
    }
  }

  const onRemoveItem = async (itemId: number) => {
    if (!rx) return
    try {
      await removeItem(rx.id, itemId)
      await refreshRx(rx.id)
    } catch (e: any) {
      void message.error(e?.response?.data?.message || '移除药品失败')
    }
  }

  const onSave = async () => {
    if (!rx) {
      void message.warning('请先创建处方')
      return
    }
    if (blockers.length > 0 && !overrideReason.trim()) {
      setShowBlockers(true)
      void message.warning('存在过敏/交互等阻断项，请填写覆盖理由后重试')
      return
    }
    setSaving(true)
    try {
      await savePrescription(rx.id, overrideReason.trim() || null)
      void message.success('处方保存成功')
      getHistory().then(setHistory).catch(() => undefined)
    } catch (e: any) {
      void message.error(e?.response?.data?.message || '保存失败')
    } finally {
      setSaving(false)
    }
  }

  const onPdf = async () => {
    if (!rx) {
      void message.warning('请先创建处方')
      return
    }
    try {
      const { fileName } = await generatePdf(rx.id)
      const blob = await fetchPdfBlob(rx.id)
      const url = URL.createObjectURL(blob)
      const win = window.open(url, '_blank')
      if (!win) {
        // 弹窗被拦截时退回下载
        const a = document.createElement('a')
        a.href = url
        a.download = fileName
        a.click()
      }
      setTimeout(() => URL.revokeObjectURL(url), 60_000)
    } catch (e: any) {
      void message.error(e?.response?.data?.message || '生成 PDF 失败')
    }
  }

  const onPickHistory = async (row: PrescriptionHistory) => {
    try {
      const p = await getPrescription(row.id)
      if (p) setRx(p)
    } catch {
      void message.error('加载处方失败')
    }
  }

  // ── 个性化：快捷词填入 ──
  const applyChief = (word: string) => setChief((c) => (c ? `${c}；${word}` : word))
  const applyDiag = (word: string) => setDiagnosis((d) => (d ? `${d}\n${word}` : word))

  // ── 个性化：套用模板 → 填充诊断 + 逐个加药 ──
  const applyTemplate = async (tpl: PrescriptionTemplate) => {
    if (!rx) {
      void message.warning('请先创建处方，再套用模板')
      return
    }
    if (tpl.diagnosisText) setDiagnosis(tpl.diagnosisText)
    if (tpl.prescriptionType) setRxType(tpl.prescriptionType)
    try {
      for (const it of tpl.items) {
        await addItem(rx.id, {
          drugId: it.drugId, dose: it.dose, doseUnit: it.doseUnit,
          frequency: it.frequency, route: it.route,
          durationDays: it.durationDays, qty: it.qty,
        })
      }
      await refreshRx(rx.id)
      void message.success(`已套用模板「${tpl.name}」`)
    } catch (e: any) {
      void message.error(e?.response?.data?.message || '套用模板失败')
    }
  }

  // ── 个性化：把当前处方保存为模板 ──
  const saveAsTemplate = async () => {
    if (!rx) {
      void message.warning('请先创建处方')
      return
    }
    if (rx.items.length === 0) {
      void message.warning('处方尚无药品，暂不能存为模板')
      return
    }
    const name = window.prompt('请输入模板名称')
    if (!name?.trim()) return
    const tpl: PrescriptionTemplate = {
      name: name.trim(),
      diagnosisText: diagnosis.trim() || rx.diagnosisText,
      prescriptionType: rxType,
      items: rx.items.map((i) => ({
        drugId: i.drugId, drugName: i.drugName, spec: i.spec,
        dose: i.dose, doseUnit: i.doseUnit, frequency: i.frequency, route: i.route,
        durationDays: i.durationDays, qty: i.qty, packQuantity: i.packQuantity, unitPrice: i.unitPrice,
      })),
    }
    const next = { ...personality, templates: [...personality.templates.filter((t) => t.name !== tpl.name), tpl] }
    setPersonality(next)
    try {
      await savePersonality(next)
      void message.success(`已保存为模板「${tpl.name}」`)
    } catch (e: any) {
      void message.error(e?.response?.data?.message || '保存模板失败')
    }
  }

  const itemColumns = [
    { title: '药品', dataIndex: 'drugName' },
    { title: '规格', dataIndex: 'spec' },
    { title: '数量', dataIndex: 'qty' },
    { title: '单价', dataIndex: 'unitPrice', render: (v: number) => `¥${v.toFixed(2)}` },
    { title: '小计', dataIndex: 'subtotal', render: (v: number) => `¥${v.toFixed(2)}` },
    {
      title: '操作',
      key: 'op',
      render: (_: unknown, it: PrescriptionItem) => (
        <Button type="text" danger icon={<DeleteOutlined />} onClick={() => onRemoveItem(it.id)} />
      ),
    },
  ]

  const histColumns = [
    { title: '处方号', dataIndex: 'noYearSeq' },
    { title: '患者', dataIndex: 'patientName' },
    { title: '医生', dataIndex: 'doctorName' },
    { title: '诊断', dataIndex: 'diagnosisText' },
    { title: '金额', dataIndex: 'totalAmount', render: (v: number) => `¥${v.toFixed(2)}` },
    { title: '处方类型', dataIndex: 'type', render: (v: number) => <Tag>{TYPE_LABEL[v] ?? v}</Tag> },
    { title: '状态', dataIndex: 'status', render: (v: number) => <Tag color={v === 1 ? 'green' : 'default'}>{STATUS_LABEL[v] ?? v}</Tag> },
  ]

  return (
    <div style={{ display: 'grid', gridTemplateColumns: '3fr 2fr', gap: 16, alignItems: 'start' }}>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        {/* 患者选择 */}
        <Card title="选择患者" size="small">
          <AutoComplete
            style={{ width: '100%' }}
            value={ptName}
            options={ptOpts}
            onSearch={onPtSearch}
            onSelect={(_, opt) => {
              const o = opt as unknown as { patient: PatientDto }
              setPatient(o.patient)
              setPtName(o.patient.name)
            }}
            placeholder="输入姓名 / 手机号联想选择患者，新患者请先在【患者管理】建档"
          />
          {patient && (
            <div style={{ marginTop: 8 }}>
              <Tag color="green">{patient.name}</Tag>
              <span style={{ marginLeft: 8 }}>
                {patient.gender} · {patient.phone}
              </span>
              {patient.allergies && (
                <span style={{ marginLeft: 8, color: '#cf1322' }}>过敏史：{patient.allergies}</span>
              )}
            </div>
          )}
        </Card>

        {/* 病历区 */}
        <Card title="门诊病历" size="small">
          <Row gutter={8}>
            <Col span={12}>
              <Input placeholder="主诉" value={chief} onChange={(e) => setChief(e.target.value)} />
            </Col>
            <Col span={12}>
              <Select
                style={{ width: '100%' }}
                value={rxType}
                onChange={(v) => setRxType(v)}
                options={[
                  { value: 0, label: '普通处方' },
                  { value: 1, label: '急诊处方' },
                  { value: 2, label: '儿科处方' },
                ]}
              />
            </Col>
          </Row>
          <Input.TextArea
            style={{ marginTop: 8 }}
            rows={2}
            placeholder="临床诊断"
            value={diagnosis}
            onChange={(e) => setDiagnosis(e.target.value)}
          />
          <Space size={[8, 8]} wrap style={{ marginTop: 8 }}>
            <InputNumber
              style={{ width: 118 }} min={0.1} max={500} step={0.5} precision={2}
              value={weight} onChange={(v) => setWeight(v)} placeholder="体重" addonAfter="kg"
            />
            <InputNumber
              style={{ width: 118 }} min={30} max={45} step={0.1} precision={1}
              value={temperature} onChange={(v) => setTemperature(v)} placeholder="体温" addonAfter="°C"
            />
            <InputNumber
              style={{ width: 130 }} min={40} max={250} precision={0}
              value={systolic} onChange={(v) => setSystolic(v)} placeholder="收缩压" addonAfter="mmHg"
            />
            <InputNumber
              style={{ width: 130 }} min={20} max={150} precision={0}
              value={diastolic} onChange={(v) => setDiastolic(v)} placeholder="舒张压" addonAfter="mmHg"
            />
            <InputNumber
              style={{ width: 118 }} min={20} max={250} precision={0}
              value={heartRate} onChange={(v) => setHeartRate(v)} placeholder="心率" addonAfter="次/分"
            />
            <InputNumber
              style={{ width: 128 }} min={0} max={10000} precision={2}
              value={fee} onChange={(v) => setFee(v ?? 0)} placeholder="诊疗费" prefix="¥"
            />
          </Space>
          <div style={{ color: '#8c8c8c', fontSize: 12, marginTop: 6 }}>
            体征为本次就诊实时数据（可选，随处方存档）；诊疗费计入处方总额。
          </div>
          {personality.commonChiefComplaints?.length > 0 && (
            <Space size={[4, 4]} wrap style={{ marginTop: 8 }}>
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>快捷主诉：</Typography.Text>
              {personality.commonChiefComplaints.slice(0, 8).map((w) => (
                <Tag key={w} style={{ cursor: 'pointer' }} onClick={() => applyChief(w)}>{w}</Tag>
              ))}
            </Space>
          )}
          {personality.commonDiagnoses?.length > 0 && (
            <Space size={[4, 4]} wrap style={{ marginTop: 6 }}>
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>快捷诊断：</Typography.Text>
              {personality.commonDiagnoses.slice(0, 8).map((w) => (
                <Tag key={w} color="blue" style={{ cursor: 'pointer' }} onClick={() => applyDiag(w)}>{w}</Tag>
              ))}
            </Space>
          )}
          <Space wrap style={{ marginTop: 8 }}>
            <Button type="primary" onClick={onCreate}>
              创建处方
            </Button>
            {personality.templates?.length > 0 && (
              <Select
                size="middle"
                style={{ width: 200 }}
                placeholder="套用我的处方模板"
                value={null}
                onChange={(name) => {
                  const tpl = personality.templates.find((t) => t.name === name)
                  if (tpl) void applyTemplate(tpl)
                }}
                options={personality.templates.map((t) => ({ value: t.name, label: t.name }))}
              />
            )}
            <Button icon={<SaveOutlined />} onClick={() => void saveAsTemplate()}>
              存为模板
            </Button>
          </Space>
        </Card>

        {/* 处方笺 */}
        <Card
          size="small"
          title={
            rx
              ? `处方笺 · ${rx.noYearSeq} · ${rx.patientName} · ${TYPE_LABEL[rx.type] ?? ''}`
              : '处方笺'
          }
        >
          {rx ? (
            <>
              {showBlockers && blockers.length > 0 && (
                <Alert
                  style={{ marginBottom: 12 }}
                  type="warning"
                  showIcon
                  message="存在用药阻断项，请确认后填写覆盖理由"
                  description={
                    <ul style={{ margin: 0, paddingLeft: 18 }}>
                      {blockers.map((b) => (
                        <li key={b}>{b}</li>
                      ))}
                    </ul>
                  }
                />
              )}
              <Table
                rowKey="id"
                size="small"
                columns={itemColumns}
                dataSource={rx.items}
                pagination={false}
                footer={() => (
                  <Row justify="space-between" align="middle">
                    <span>药品项数：{rx.items.length}/5</span>
                    <Space>
                      <Input
                        style={{ width: 240 }}
                        placeholder="覆盖理由（有阻断项时必填）"
                        value={overrideReason}
                        onChange={(e) => setOverrideReason(e.target.value)}
                      />
                      <Button type="primary" icon={<SaveOutlined />} loading={saving} onClick={onSave}>
                        保存
                      </Button>
                      <Button icon={<FilePdfOutlined />} onClick={onPdf}>
                        PDF
                      </Button>
                    </Space>
                  </Row>
                )}
              />
              <div style={{ marginTop: 12, textAlign: 'right' }}>
                <Space size="large">
                  <span>药品小计：¥{shownDrugSum.toFixed(2)}</span>
                  <span>诊疗费：¥{shownFee.toFixed(2)}</span>
                  <span>
                    处方总额：<Tag color="blue" style={{ fontSize: 16 }}>¥{shownTotal.toFixed(2)}</Tag>
                  </span>
                </Space>
              </div>
            </>
          ) : (
            <div style={{ textAlign: 'center', color: '#999', padding: 24 }}>
              点击「创建处方」开始新的就诊记录
            </div>
          )}
        </Card>
      </div>

      {/* 药品选择 */}
      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        <Card title="添加药品（限 5 种）" size="small">
          <Space direction="vertical" style={{ width: '100%' }}>
            <Select
              showSearch
              optionFilterProp="label"
              style={{ width: '100%' }}
              placeholder="选择药品"
              value={selDrugId}
              onChange={setSelDrugId}
              options={drugs.map((d) => ({
                value: d.id,
                label: `${d.genericNameCn}（${d.spec}）`,
                extra: d,
              }))}
              optionRender={(o) => {
                const d = (o?.data as unknown as { extra: Drug })?.extra
                return (
                  <span>
                    {d.genericNameCn}（{d.spec}）· 库存 {d.availableQty}
                    {d.retailPriceRef ? ` · ¥${d.retailPriceRef.toFixed(2)}` : ''}
                  </span>
                )
              }}
            />
            <Row gutter={8}>
              <Col span={8}>
                <InputNumber style={{ width: '100%' }} min={0.1} step={0.5} value={dose} onChange={(v) => setDose(v ?? 1)} placeholder="每次用量" />
              </Col>
              <Col span={16}>
                <Select value={doseUnit} onChange={setDoseUnit} options={['mg', 'g', '粒', '片', 'ml', '支'].map((u) => ({ value: u, label: u }))} />
              </Col>
            </Row>
            <Row gutter={8}>
              <Col span={12}>
                <Input value={frequency} onChange={(e) => setFrequency(e.target.value)} placeholder="频次" />
              </Col>
              <Col span={12}>
                <Input value={route} onChange={(e) => setRoute(e.target.value)} placeholder="途径" />
              </Col>
            </Row>
            <Row gutter={8}>
              <Col span={8}>
                <InputNumber style={{ width: '100%' }} min={1} max={84} value={durationDays} onChange={(v) => setDurationDays(v ?? 7)} addonAfter="天" />
              </Col>
              <Col span={8}>
                <InputNumber style={{ width: '100%' }} min={1} max={999} value={qty} onChange={(v) => setQty(v ?? 1)} placeholder="数量" />
              </Col>
              <Col span={8}>
                <Button type="primary" icon={<PlusOutlined />} onClick={onAddItem} block>
                  加药
                </Button>
              </Col>
            </Row>
          </Space>
        </Card>

        <Card title="处方历史" size="small">
          <Table
            rowKey="id"
            size="small"
            columns={histColumns}
            dataSource={history.slice(0, 10)}
            pagination={false}
            scroll={{ y: 400 }}
            onRow={(row) => ({ onClick: () => onPickHistory(row), style: { cursor: 'pointer' } })}
          />
        </Card>
      </div>
    </div>
  )
}

const STATUS_LABEL: Record<number, string> = {
  0: '草稿',
  1: '已保存',
  2: '已收费',
  3: '已作废',
  4: '已审核',
  5: '已发药',
}