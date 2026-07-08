using System;
using System.Collections.Generic;
using System.Linq;
using SettleManager.Domain;
using SettleManager.Repository;

namespace SettleManager.Services
{
    /// <summary>정산 생성/확정/배치 처리 오케스트레이션 서비스</summary>
    public class SettlementService
    {
        private readonly SettleRepository _settleRepo;
        private const double FEE_RATE = 0.015;  // 가맹점 기본 수수료율 1.5%
        private const double VAT_RATE = 0.1;     // 부가세율 10%

        public SettlementService(string connectionString)
        {
            _settleRepo = new SettleRepository(connectionString);
        }

        /// <summary>일별 정산 생성 — CC: 16</summary>
        public SettleResult CreateDailySettle(string merchantId, DateTime settleDate,
            List<PaymentSummary> payments)
        {
            if (string.IsNullOrEmpty(merchantId))
                return Fail("SE001", "가맹점 ID가 없습니다");
            if (payments == null || payments.Count == 0)
                return Fail("SE002", "정산 대상 결제 내역이 없습니다");

            var approvedPayments = payments.Where(p => p.IsApproved && !p.IsRefunded).ToList();
            if (!approvedPayments.Any())
                return Fail("SE003", "승인 완료된 결제가 없습니다");

            long totalAmount = approvedPayments.Sum(p => p.Amount);
            long feeAmount = (long)Math.Round(totalAmount * FEE_RATE);
            long vatOnFee = (long)Math.Round(feeAmount * VAT_RATE);
            long netAmount = totalAmount - feeAmount - vatOnFee;

            if (netAmount <= 0)
                return Fail("SE004", "수수료 차감 후 정산금액이 0원 이하입니다");

            string settleNo = GenerateSettleNo(merchantId, settleDate, SettleType.Daily);
            var existing = _settleRepo.GetBySettleNo(settleNo);
            if (existing != null)
                return Fail("SE005", "해당 날짜의 일별 정산이 이미 존재합니다");

            var settle = new Settlement
            {
                SettleNo = settleNo,
                MerchantId = merchantId,
                SettleType = SettleType.Daily,
                SettleDate = settleDate.Date,
                TotalAmount = totalAmount,
                FeeAmount = feeAmount,
                VatAmount = vatOnFee,
                NetAmount = netAmount,
                Status = SettleStatus.Pending
            };

            long settleId = _settleRepo.Insert(settle);

            foreach (var payment in approvedPayments)
            {
                var detail = new SettleDetail
                {
                    SettleId = settleId,
                    PaymentKey = payment.PaymentKey,
                    Amount = payment.Amount,
                    FeeAmount = (long)Math.Round(payment.Amount * FEE_RATE),
                    ApprovedAt = payment.ApprovedAt
                };
                _settleRepo.InsertDetail(detail);
            }

            _settleRepo.UpsertDailySummary(new DailySettleSummary
            {
                MerchantId = merchantId,
                SettleDate = settleDate.Date,
                TxCount = approvedPayments.Count,
                TotalAmount = totalAmount,
                TotalFee = feeAmount + vatOnFee,
                NetAmount = netAmount
            });

            return new SettleResult
            {
                IsSuccess = true,
                ResultCode = "0000",
                ResultMessage = "정산 생성 완료",
                SettleId = settleId,
                NetAmount = netAmount
            };
        }

        /// <summary>정산 확정 처리 — CC: 10</summary>
        public SettleResult ConfirmSettle(string settleNo)
        {
            if (string.IsNullOrEmpty(settleNo))
                return Fail("SE010", "정산번호가 없습니다");

            var settle = _settleRepo.GetBySettleNo(settleNo);
            if (settle == null)
                return Fail("SE011", "정산 정보를 찾을 수 없습니다");
            if (settle.Status == SettleStatus.Completed)
                return Fail("SE012", "이미 확정된 정산입니다");
            if (settle.Status == SettleStatus.Failed)
                return Fail("SE013", "실패 상태의 정산은 확정할 수 없습니다");
            if (settle.Status == SettleStatus.Held)
                return Fail("SE014", "보류 중인 정산입니다. 보류 해제 후 확정하세요");

            bool updated = _settleRepo.UpdateStatus(settleNo, SettleStatus.Completed);
            if (!updated)
                return Fail("SE015", "정산 상태 업데이트에 실패했습니다");

            return new SettleResult
            {
                IsSuccess = true,
                ResultCode = "0000",
                ResultMessage = "정산 확정 완료",
                SettleId = settle.SettleId,
                NetAmount = settle.NetAmount
            };
        }

        /// <summary>월별 일괄 정산 배치 — CC: 13</summary>
        public List<SettleResult> RunMonthlyBatch(int year, int month, List<string> merchantIds)
        {
            var results = new List<SettleResult>();
            if (merchantIds == null || merchantIds.Count == 0)
            {
                results.Add(Fail("SE020", "처리할 가맹점 목록이 없습니다"));
                return results;
            }

            var firstDay = new DateTime(year, month, 1);
            var lastDay = firstDay.AddMonths(1).AddDays(-1);

            foreach (var merchantId in merchantIds)
            {
                try
                {
                    var summary = _settleRepo.GetDailySummary(merchantId, firstDay);
                    if (summary == null || summary.TotalAmount == 0)
                    {
                        results.Add(Fail("SE021", $"{merchantId}: 해당 월 정산 대상 없음"));
                        continue;
                    }

                    string settleNo = GenerateSettleNo(merchantId, firstDay, SettleType.Monthly);
                    var existing = _settleRepo.GetBySettleNo(settleNo);
                    if (existing != null)
                    {
                        results.Add(Fail("SE022", $"{merchantId}: 월별 정산 이미 생성됨"));
                        continue;
                    }

                    var settle = new Settlement
                    {
                        SettleNo = settleNo,
                        MerchantId = merchantId,
                        SettleType = SettleType.Monthly,
                        SettleDate = firstDay,
                        TotalAmount = summary.TotalAmount,
                        FeeAmount = summary.TotalFee,
                        VatAmount = (long)Math.Round(summary.TotalFee * VAT_RATE),
                        NetAmount = summary.NetAmount,
                        Status = SettleStatus.Pending
                    };

                    long settleId = _settleRepo.Insert(settle);
                    results.Add(new SettleResult
                    {
                        IsSuccess = true,
                        ResultCode = "0000",
                        ResultMessage = $"{merchantId}: 월별 정산 생성 완료",
                        SettleId = settleId,
                        NetAmount = summary.NetAmount
                    });
                }
                catch (Exception ex)
                {
                    results.Add(Fail("SE099", $"{merchantId}: 처리 중 오류 — {ex.Message}"));
                }
            }

            return results;
        }

        private string GenerateSettleNo(string merchantId, DateTime date, SettleType type)
        {
            string prefix = type == SettleType.Daily ? "DY" : "MM";
            return $"STL-{prefix}-{merchantId}-{date:yyyyMMdd}";
        }

        private SettleResult Fail(string code, string message)
            => new SettleResult { IsSuccess = false, ResultCode = code, ResultMessage = message };
    }

    public class PaymentSummary
    {
        public string PaymentKey { get; set; }
        public long Amount { get; set; }
        public bool IsApproved { get; set; }
        public bool IsRefunded { get; set; }
        public DateTime ApprovedAt { get; set; }
    }
}
