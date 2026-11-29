import { useEffect, useRef, useState } from 'react'
import {
  Card, Col, DatePicker, Descriptions, InputNumber, Row, Space, Statistic, Table, Tag,
} from 'antd'
import dayjs, { Dayjs } from 'dayjs'
import * as echarts from 'echarts'
import { getDailyReport, getTopDrugs } from '../api/billing'
import type { DailyReport, DrugSales } from '../api/billing'

export default function ReportsPage() {
  const [date, setDate] = useState<Dayjs>(dayjs())
  const [report, setReport] = useState<DailyReport | null>(null)
  const [range, setRange] = useState<[Dayjs, Dayjs]>([dayjs().subtract(29, 'day'), dayjs()])
  const [topN, setTopN] = useState(10)
  const [sales, setSales] = useState<DrugSales[]>([])
  const [loading, setLoading] = useState(false)
  const chartRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    void getDailyReport(date.format('YYYY-MM-DD')).then(setReport)
  }, [date])

  useEffect(() => {
    setLoading(true)
    getTopDrugs(range[0].format('YYYY-MM-DD'), range[1].format('YYYY-MM-DD'), topN)
      .then(setSales)
      .finally(() => setLoading(false))
  }, [range, topN])

  useEffect(() => {
    if (!chartRef.current) return
    const chart = echarts.init(chartRef.current)
    chart.setOption({
      tooltip: { trigger: 'axis' },
      grid: { left: 60, right: 20, bottom: 60, top: 20 },
      xAxis: {
        type: 'category',
        data: sales.map((s) => s.drugName),
        axisLabel: { rotate: 30, interval: 0 },
      },
      yAxis: { type: 'value', name: '销量' },
      series: [
        {
          name: '销量',
          type: 'bar',
          data: sales.map((s) => s.quantity),
          itemStyle: { color: '#0f766e', borderRadius: [4, 4, 0, 0] },
          barMaxWidth: 42,
        },
      ],
    })
    const onResize = () => chart.resize()
    window.addEventListener('resize', onResize)
    return () => {
      window.removeEventListener('resize', onResize)
      chart.dispose()
    }
  }, [sales])

  const salesColumns = [
    { title: '#', width: 60, render: (_: any, __: any, i: number) => <b>{i + 1}</b> },
    { title: '药品', dataIndex: 'drugName' },
    { title: '规格', dataIndex: 'spec' },
    { title: '销量', dataIndex: 'quantity', width: 110, render: (v: number) => <b>{v}</b> },
    { title: '销售额', dataIndex: 'amount', width: 120, render: (v: number) => `¥${v.toFixed(2)}` },
  ]

  return (
    <div>
      <Row gutter={16}>
        <Col span={10}>
          <Card
            title="日结报表"
            extra={<DatePicker allowClear={false} value={date} onChange={(d) => d && setDate(d)} />}
            size="small"
          >
            <Row gutter={16}>
              <Col span={8}><Statistic title="处方数" value={report?.prescriptionCount ?? 0} /></Col>
              <Col span={16}><Statistic title="有效收费总额" value={report?.totalAmount ?? 0} precision={2} prefix="¥" valueStyle={{ color: '#0f766e' }} /></Col>
            </Row>
            <Row gutter={16} style={{ marginTop: 12 }}>
              <Col span={12}><Statistic title="现金" value={report?.cashAmount ?? 0} precision={2} prefix="¥" /></Col>
              <Col span={12}><Statistic title="POS" value={report?.posAmount ?? 0} precision={2} prefix="¥" /></Col>
            </Row>
            <Descriptions size="small" column={1} style={{ marginTop: 8 }}>
              <Descriptions.Item label="口径">有效收费 = 非冲正 × — 冲正（自动扣除退费）</Descriptions.Item>
            </Descriptions>
          </Card>

          <Card title="药品销量排行" size="small" style={{ marginTop: 16 }}>
            <Space style={{ marginBottom: 12 }}>
              <DatePicker.RangePicker
                allowClear={false}
                value={range as any}
                onChange={(v) => v && setRange([v[0] as Dayjs, v[1] as Dayjs])}
              />
              <span>前</span>
              <InputNumber min={5} max={50} value={topN} onChange={(v) => setTopN(v ?? 10)} style={{ width: 70 }} />
              <span>名</span>
            </Space>
            <div ref={chartRef} style={{ height: 320 }} />
            <Table rowKey="drugId" size="small" loading={loading} dataSource={sales} columns={salesColumns} pagination={false} style={{ marginTop: 12 }} />
          </Card>
        </Col>

        <Col span={14}>
          <Card title="销售明细" size="small" loading={loading}>
            <Table
              rowKey="drugId" size="middle" loading={loading} dataSource={sales} columns={salesColumns}
              pagination={false}
            />
            {sales.length === 0 && <Tag color="default">所选日期内暂无成交处方</Tag>}
          </Card>
        </Col>
      </Row>
    </div>
  )
}