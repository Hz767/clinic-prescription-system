import { useEffect, useState } from 'react'
import {
  Alert,
  Button,
  Card,
  Col,
  Divider,
  Empty,
  Input,
  List,
  Row,
  Select,
  Space,
  Spin,
  Tag,
  Typography,
  message,
} from 'antd'
import {
  ApiOutlined,
  AuditOutlined,
  FileTextOutlined,
  MedicineBoxOutlined,
  QuestionCircleOutlined,
  ThunderboltOutlined,
} from '@ant-design/icons'
import {
  aiAsk,
  aiExtract,
  aiPrescription,
  aiRecord,
  getAiPrecheck,
  getAiStatus,
} from '../api/ai'
import type { AiStatus, PrescriptionAdvice, QaAnswer } from '../api/ai'
import { getHistory } from '../api/prescriptions'
import type { PrescriptionHistory } from '../api/prescriptions'

const { TextArea } = Input

export default function AiPage() {
  const [status, setStatus] = useState<AiStatus | null>(null)
  const [history, setHistory] = useState<PrescriptionHistory[]>([])
  const [selRxId, setSelRxId] = useState<number | undefined>(undefined)
  const [precheck, setPrecheck] = useState<{ report: string; hasBlockers: boolean } | null>(null)
  const [precheckLoading, setPrecheckLoading] = useState(false)

  // 病历 / 抽取表单
  const [chief, setChief] = useState('')
  const [diagnosis, setDiagnosis] = useState('')
  const [vitalSigns, setVitalSigns] = useState('')
  const [phistory, setPhistory] = useState('')

  const [extract, setExtract] = useState<any>(null)
  const [record, setRecord] = useState<any>(null)
  const [advice, setAdvice] = useState<PrescriptionAdvice | null>(null)
  const [answer, setAnswer] = useState<QaAnswer | null>(null)

  const [busy, setBusy] = useState<string | null>(null)

  useEffect(() => {
    getAiStatus().then(setStatus).catch(() => setStatus(null))
    getHistory()
      .then((h) => setHistory(h))
      .catch(() => undefined)
  }, [])

  const isDegraded = (o: any) => o && (o as any).degraded === true

  const runExtract = async () => {
    setBusy('正在抽取问诊要素…')
    setExtract(null)
    try {
      const r = await aiExtract({
        chiefComplaint: chief,
        diagnosis,
        vitalSigns,
        history: phistory,
      })
      isDegraded(r) ? message.warning((r as any).message) : setExtract(r)
    } catch (e: any) {
      message.error(e?.response?.data?.message || '信息抽取失败')
    } finally {
      setBusy(null)
    }
  }

  const runRecord = async () => {
    setBusy('正在生成病历草稿…')
    setRecord(null)
    try {
      const r = await aiRecord({ chiefComplaint: chief, diagnosis, vitalSigns, history: phistory })
      isDegraded(r) ? message.warning((r as any).message) : setRecord(r)
    } catch (e: any) {
      message.error(e?.response?.data?.message || '病历生成失败')
    } finally {
      setBusy(null)
    }
  }

  const runPrescription = async () => {
    setBusy('正在生成处方建议…')
    setAdvice(null)
    try {
      const r = await aiPrescription(record?.diagnosis || diagnosis)
      isDegraded(r) ? message.warning((r as any).message) : setAdvice(r as PrescriptionAdvice)
    } catch (e: any) {
      message.error(e?.response?.data?.message || '处方建议失败')
    } finally {
      setBusy(null)
    }
  }

  // 答疑
  const [question, setQuestion] = useState('')
  const runAsk = async () => {
    if (!question.trim()) {
      message.warning('请输入问题')
      return
    }
    setBusy('正在答疑…')
    setAnswer(null)
    try {
      const context = `诊断：${record?.diagnosis || diagnosis}；主诉：${chief}；体征：${vitalSigns}`
      const r = await aiAsk(context, question)
      isDegraded(r) ? message.warning((r as any).message) : setAnswer(r as QaAnswer)
    } catch (e: any) {
      message.error(e?.response?.data?.message || '答疑失败')
    } finally {
      setBusy(null)
    }
  }

  const runPrecheck = async () => {
    if (!selRxId) {
      message.warning('请先选择要预审的处方')
      return
    }
    setPrecheckLoading(true)
    setPrecheck(null)
    try {
      const r = await getAiPrecheck(selRxId)
      setPrecheck(r)
    } catch (e: any) {
      message.error(e?.response?.data?.message || '预审失败')
    } finally {
      setPrecheckLoading(false)
    }
  }

  const inputCard = (
    <Card
      size="small"
      title={
        <Space>
          <FileTextOutlined />
          <span>问诊要素</span>
        </Space>
      }
      style={{ marginBottom: 16 }}
    >
      <Space direction="vertical" style={{ width: '100%' }} size="small">
        <TextArea
          placeholder="主诉（如：咳嗽三天，有黄痰，发烧）"
          value={chief}
          onChange={(e) => setChief(e.target.value)}
          autoSize={{ minRows: 2, maxRows: 3 }}
        />
        <TextArea
          placeholder="初步诊断（可选）"
          value={diagnosis}
          onChange={(e) => setDiagnosis(e.target.value)}
          autoSize={{ minRows: 1, maxRows: 2 }}
        />
        <Row gutter={8}>
          <Col span={12}>
            <Input placeholder="体征（体温/血压/心率）" value={vitalSigns} onChange={(e) => setVitalSigns(e.target.value)} />
          </Col>
          <Col span={12}>
            <Input placeholder="既往史（如过敏史）" value={phistory} onChange={(e) => setPhistory(e.target.value)} />
          </Col>
        </Row>
        <Space>
          <Button type="primary" icon={<ThunderboltOutlined />} onClick={runExtract} loading={busy === '正在抽取问诊要素…'}>
            抽取问诊要素
          </Button>
          <Button icon={<FileTextOutlined />} onClick={runRecord} loading={busy === '正在生成病历草稿…'}>
            生成病历草稿
          </Button>
          <Button icon={<MedicineBoxOutlined />} onClick={runPrescription} loading={busy === '正在生成处方建议…'}>
            生成处方建议
          </Button>
        </Space>
      </Space>
    </Card>
  )

  const reportPlain = (text: string) =>
    text
      .split('\n')
      .map((l) => l.trim())
      .filter(Boolean)

  return (
    <div style={{ padding: 16 }}>
      <Card size="small" style={{ marginBottom: 16 }}>
        <Space size="large">
          <ApiOutlined style={{ fontSize: 20, color: status?.configured ? '#16a34a' : '#d97706' }} />
          <div>
            <Typography.Text strong>AI 辅助 · {status?.provider ?? '…'}</Typography.Text>
            <div>
              <Typography.Text type="secondary">{status?.message ?? '正在检测…'}</Typography.Text>
            </div>
          </div>
          {status?.configured === false && (
            <Alert type="warning" showIcon message="离线模拟模式（未配置 DeepSeek Key），仅演示链路，无真实 AI 结果" />
          )}
        </Space>
      </Card>

      <Divider orientation="horizontal" titlePlacement="left">⚙️ 处方 AI 预审（规则引擎，纯本地）</Divider>
      <Card size="small" style={{ marginBottom: 16 }}>
        <Space>
          <Select
            style={{ width: 320 }}
            placeholder="选择要预审的处方"
            value={selRxId}
            onChange={setSelRxId}
            options={history.map((h) => ({
              value: h.id,
              label: `${h.noYearSeq} | ${h.patientName} | ${h.diagnosisText}`,
            }))}
          />
          <Button type="primary" icon={<AuditOutlined />} onClick={runPrecheck} loading={precheckLoading}>
            执行 7 项规则预审
          </Button>
        </Space>
        {precheck && (
          <div style={{ marginTop: 16, background: precheck.hasBlockers ? '#fef2f2' : '#f0fdf4', border: `1px solid ${precheck.hasBlockers ? '#fecaca' : '#bbf7d0'}`, borderRadius: 8, padding: '12 16' }}>
            <Typography.Text strong style={{ color: precheck.hasBlockers ? '#b91c1c' : '#166534' }}>
              {precheck.hasBlockers ? '检测到需要人工处理的严重项' : '预审通过'}
            </Typography.Text>
            <ul style={{ margin: '8px 0 0 20px', padding: 0 }}>
              {reportPlain(precheck.report).map((line, i) => (
                <li key={i} style={{ color: precheck.hasBlockers ? '#7f1d1d' : '#166534', margin: '4px 0' }}>
                  {line}
                </li>
              ))}
            </ul>
          </div>
        )}
      </Card>

      <Divider orientation="horizontal" titlePlacement="left">🤖 DeepSeek 智能问答</Divider>
      {inputCard}

      {busy && (
        <div style={{ textAlign: 'center', padding: 24 }}>
          <Spin tip={busy} />
        </div>
      )}

      <Row gutter={16}>
        <Col span={12}>
          <Card size="small" title="抽取的问诊要素" style={{ marginBottom: 16 }}>
            {extract && !isDegraded(extract) ? (
              <div>
                {extract.keyFindings?.length > 0 && (
                  <div style={{ marginBottom: 8 }}>
                    <Typography.Text type="secondary">关键发现：</Typography.Text>
                    <div>{extract.keyFindings.map((k: string) => <Tag key={k}>{k}</Tag>)}</div>
                  </div>
                )}
                {extract.suggestedExams?.length > 0 && (
                  <div>
                    <Typography.Text type="secondary">建议检查：</Typography.Text>
                    <div>{extract.suggestedExams.map((k: string) => <Tag key={k} color="blue">{k}</Tag>)}</div>
                  </div>
                )}
              </div>
            ) : (
              <Empty description="点击左上角按钮抽取问诊要素" image={Empty.PRESENTED_IMAGE_SIMPLE} />
            )}
          </Card>
        </Col>
        <Col span={12}>
          <Card size="small" title="病历草稿（医生可编辑）" style={{ marginBottom: 16 }}>
            {record && !isDegraded(record) ? (
              <Space direction="vertical" style={{ width: '100%' }}>
                <div><Typography.Text type="secondary">主诉：</Typography.Text>{record.chiefComplaint}</div>
                <div><Typography.Text type="secondary">现病史：</Typography.Text>{record.history || '（无）'}</div>
                <div><Typography.Text type="secondary">查体：</Typography.Text>{record.exam || '（无）'}</div>
                <div><Typography.Text type="secondary">拟诊断：</Typography.Text>{record.diagnosis || '（无）'}</div>
                <div><Typography.Text type="secondary">治疗计划：</Typography.Text>{record.plan || '（无）'}</div>
              </Space>
            ) : (
              <Empty description="点击生成病历草稿" image={Empty.PRESENTED_IMAGE_SIMPLE} />
            )}
          </Card>
        </Col>
      </Row>

      <Row gutter={16}>
        <Col span={12}>
          <Card size="small" title="AI 处方建议（仅参考，不入库）" style={{ marginBottom: 16 }}>
            {advice && advice.candidates?.length > 0 ? (
              <div>
                <List
                  size="small"
                  dataSource={advice.candidates}
                  renderItem={(c) => (
                    <List.Item>
                      <List.Item.Meta
                        title={
                          <Space>
                            <MedicineBoxOutlined style={{ color: '#0ea5e9' }} />
                            <span>{c.drugName}</span>
                            {c.dose && <Tag color="geekblue">{c.dose}{c.doseUnit}</Tag>}
                            {c.frequency && <Tag>{c.frequency}</Tag>}
                            {c.route && <Tag color="green">{c.route}</Tag>}
                            {c.durationDays && <Tag color="orange">{c.durationDays}天</Tag>}
                          </Space>
                        }
                        description={c.note}
                      />
                    </List.Item>
                  )}
                />
                {advice.cautions?.length > 0 && (
                  <Alert type="warning" showIcon message="注意事项" description={advice.cautions.join('；')} style={{ marginTop: 8 }} />
                )}
              </div>
            ) : (
              <Empty description="点击生成处方建议" image={Empty.PRESENTED_IMAGE_SIMPLE} />
            )}
          </Card>
        </Col>
        <Col span={12}>
          <Card size="small" title="AI 医患答疑" style={{ marginBottom: 16 }}>
            <Space.Compact style={{ width: '100%', marginBottom: 12 }}>
              <Input placeholder="输入患者问题…" value={question} onChange={(e) => setQuestion(e.target.value)} onPressEnter={runAsk} />
              <Button type="primary" icon={<QuestionCircleOutlined />} onClick={runAsk} loading={busy === '正在答疑…'}>
                提问
              </Button>
            </Space.Compact>
            {answer && (
              <div>
                <Alert type="success" showIcon message="AI 解答" description={answer.conclusion} />
                {answer.citations?.length > 0 && (
                  <div style={{ marginTop: 8 }}>
                    <Typography.Text type="secondary">引证：</Typography.Text>
                    {answer.citations.map((c) => <Tag key={c}>{c}</Tag>)}
                  </div>
                )}
              </div>
            )}
          </Card>
        </Col>
      </Row>

      <Alert
        type="info"
        showIcon
        message="安全说明"
        description="本页所有 AI 输出均为建议，最终处方通过、保存、收费仍由系统确定性校验把关，AI 不触碰任何写库操作。"
        style={{ marginTop: 8 }}
      />
    </div>
  )
}