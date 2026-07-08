using System;
using System.Web.Http;
using CorePlatform.Infrastructure.Cache;
using CorePlatform.Infrastructure.Database;
using CorePlatform.Infrastructure.Security;
using CorePlatform.Repository;
using CorePlatform.Service;

namespace CorePlatform.API
{
    /// <summary>
    /// ASP.NET WebAPI 진입점 — 의존성 주입 및 앱 구성
    /// </summary>
    public class Program
    {
        public static void Main(string[] args)
        {
            var config = new HttpConfiguration();

            // 라우트 설정 — Attribute Routing 우선
            config.MapHttpAttributeRoutes();
            config.Routes.MapHttpRoute(
                name: "DefaultApi",
                routeTemplate: "api/{controller}/{id}",
                defaults: new { id = RouteParameter.Optional }
            );

            // 직렬화 설정 — camelCase JSON
            config.Formatters.JsonFormatter.SerializerSettings.ContractResolver =
                new Newtonsoft.Json.Serialization.CamelCasePropertyNamesContractResolver();

            // 의존성 등록
            var container = BuildContainer(config);

            Console.WriteLine($"[CorePlatform API] 서버 시작: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");
            Console.WriteLine("[CorePlatform API] Ctrl+C로 종료");
            Console.ReadLine();
        }

        private static IServiceProvider BuildContainer(HttpConfiguration config)
        {
            var connectionString = Environment.GetEnvironmentVariable("DB_CONNECTION_STRING")
                ?? throw new InvalidOperationException("환경변수 DB_CONNECTION_STRING이 필요합니다.");

            // Infrastructure
            var dbManager = new DbConnectionManager(connectionString);
            var cacheManager = new CacheManager();
            var tokenManager = new TokenManager();

            // Repository
            var paymentRepo = new PaymentRepository(dbManager);
            var settlementRepo = new SettlementRepository(dbManager);
            var refundRepo = new RefundRepository(dbManager);
            var merchantRepo = new MerchantRepository(dbManager);
            var txRepo = new TransactionRepository(dbManager);
            var auditRepo = new AuditRepository(dbManager);
            var notifRepo = new NotificationRepository(dbManager);

            // UnitOfWork 팩토리 — 실제 구현은 요청당 생성 (여기서는 시뮬레이션)
            var uow = new Infrastructure.Database.UnitOfWork(dbManager);

            // Service (의존성 주입 순서 준수)
            var notificationService = new NotificationService(notifRepo, merchantRepo, auditRepo);
            var approvalService = new ApprovalService(auditRepo, notificationService);
            var fraudService = new FraudDetectionService(paymentRepo, merchantRepo, auditRepo, cacheManager);

            var paymentService = new PaymentService(
                paymentRepo, merchantRepo, fraudService,
                notificationService, auditRepo, cacheManager, uow);

            var settlementService = new SettlementService(
                settlementRepo, txRepo, merchantRepo,
                notificationService, auditRepo, cacheManager);

            var refundService = new RefundService(
                refundRepo, paymentRepo, merchantRepo,
                approvalService, notificationService, auditRepo, cacheManager);

            var batchProcessor = new BatchProcessor(
                settlementService, notificationService, merchantRepo, auditRepo);

            var reconciliationService = new ReconciliationService(
                txRepo, settlementRepo, auditRepo, notificationService, cacheManager);

            Console.WriteLine("[CorePlatform API] 의존성 주입 완료");
            Console.WriteLine($"  - DB: {connectionString[..Math.Min(30, connectionString.Length)]}...");
            Console.WriteLine("  - Services: Payment, Settlement, Refund, Fraud, Notification, Reconciliation, Batch");

            // 실제 DI 컨테이너는 Autofac/Unity 사용 권장
            return null;
        }
    }
}
