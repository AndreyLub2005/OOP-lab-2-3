using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace OopMonitoringLab
{
    // ==========================
    // 1. МОДЕЛЬ ЗАПРОСА И ОТВЕТА
    // ==========================

    public class Request
    {
        public string ServiceName { get; set; }
        public int PayloadSize { get; set; }
        public int? DeadlineMs { get; set; }

        public Request(string serviceName, int payloadSize, int? deadlineMs = null)
        {
            ServiceName = serviceName;
            PayloadSize = payloadSize;
            DeadlineMs = deadlineMs;
        }
    }

    public class Response
    {
        public bool IsSuccess { get; set; }
        public int LatencyMs { get; set; }
        public string ErrorCode { get; set; }
        public string ErrorMessage { get; set; }

        public Response(bool isSuccess, int latencyMs, string errorCode = null, string errorMessage = null)
        {
            IsSuccess = isSuccess;
            LatencyMs = latencyMs;
            ErrorCode = errorCode;
            ErrorMessage = errorMessage;
        }
    }

    // ================================
    // 2. ИНТЕРФЕЙС СЕРВИСА
    // ================================

    public interface IService
    {
        string Name { get; }
        int BaseLatencyMs { get; }
        double FailureProbability { get; }

        Response Process(Request request);
    }

    // ================================
    // 3. БАЗОВЫЙ КЛАСС СЕРВИСА
    // ================================

    public abstract class ServiceBase : IService
    {
        private static readonly Random _random = new Random();

        public string Name { get; protected set; }
        public int BaseLatencyMs { get; protected set; }
        public double FailureProbability { get; protected set; }

        protected ServiceBase(string name, int baseLatencyMs, double failureProbability)
        {
            Name = name;
            BaseLatencyMs = baseLatencyMs;
            FailureProbability = failureProbability;
        }

        public virtual Response Process(Request request)
        {
            // Генерация задержки с нормальным распределением вокруг базовой
            int latency = GenerateLatency();

            // Моделирование успеха/неудачи
            bool isSuccess = _random.NextDouble() > FailureProbability;

            Response response;
            if (isSuccess)
            {
                response = new Response(true, latency);
            }
            else
            {
                response = new Response(false, latency, "SERVICE_ERROR", "Service processing failed");
            }

            Log(request, response);
            return response;
        }

        protected virtual int GenerateLatency()
        {
            // Генерация задержки с нормальным распределением
            double stdDev = BaseLatencyMs * 0.3; // 30% стандартное отклонение
            double normalValue = _random.NextDouble() * 2 - 1;
            int latency = (int)(BaseLatencyMs + normalValue * stdDev);
            return Math.Max(10, latency); // Минимальная задержка 10 мс
        }

        protected virtual void Log(Request request, Response response)
        {
            string status = response.IsSuccess ? "SUCCESS" : "FAILED";
            Console.WriteLine($"[{Name}] Processing request: Size={request.PayloadSize}, " +
                            $"Latency={response.LatencyMs}ms, Status={status}");
        }
    }

    public class FastService : ServiceBase
    {
        public FastService() : base("FastService", baseLatencyMs: 50, failureProbability: 0.05) { }
    }

    public class SlowService : ServiceBase
    {
        public SlowService() : base("SlowService", baseLatencyMs: 200, failureProbability: 0.15) { }
    }

    // ================================
    // 4. МЕТРИКИ И СБОР НАБЛЮДАЕМОСТИ
    // ================================

    public class ServiceMetrics
    {
        public string ServiceName { get; }

        public int TotalRequests { get; private set; }
        public int SuccessfulRequests { get; private set; }
        public int FailedRequests { get; private set; }

        public double AverageLatencyMs { get; private set; }
        public int MaxLatencyMs { get; private set; }

        public ServiceMetrics(string serviceName)
        {
            ServiceName = serviceName;
            TotalRequests = 0;
            SuccessfulRequests = 0;
            FailedRequests = 0;
            AverageLatencyMs = 0;
            MaxLatencyMs = 0;
        }

        public double ErrorRate => TotalRequests == 0 ? 0 : (double)FailedRequests / TotalRequests;

        public void Update(Response response)
        {
            TotalRequests++;

            if (response.IsSuccess)
            {
                SuccessfulRequests++;
            }
            else
            {
                FailedRequests++;
            }

            // Обновление средней задержки
            AverageLatencyMs = (AverageLatencyMs * (TotalRequests - 1) + response.LatencyMs) / TotalRequests;

            // Обновление максимальной задержки
            if (response.LatencyMs > MaxLatencyMs)
            {
                MaxLatencyMs = response.LatencyMs;
            }
        }
    }

    public interface IMetricsCollector
    {
        void RegisterService(IService service);
        void Record(Request request, Response response);
        IReadOnlyCollection<ServiceMetrics> GetCurrentMetrics();
    }

    public class InMemoryMetricsCollector : IMetricsCollector
    {
        private readonly Dictionary<string, ServiceMetrics> _metricsByService = new Dictionary<string, ServiceMetrics>();

        public void RegisterService(IService service)
        {
            if (!_metricsByService.ContainsKey(service.Name))
            {
                _metricsByService[service.Name] = new ServiceMetrics(service.Name);
            }
        }

        public void Record(Request request, Response response)
        {
            if (_metricsByService.ContainsKey(request.ServiceName))
            {
                _metricsByService[request.ServiceName].Update(response);
            }
        }

        public IReadOnlyCollection<ServiceMetrics> GetCurrentMetrics()
        {
            return _metricsByService.Values.ToList().AsReadOnly();
        }
    }

    // ================================
    // 5. ОЦЕНКА "ЗДОРОВЬЯ" СЕРВИСА
    // ================================

    public enum ServiceHealth
    {
        Healthy,
        Degraded,
        Unhealthy
    }

    public class ServiceHealthEvaluator
    {
        public double MaxHealthyErrorRate { get; set; } = 0.05;
        public double MaxDegradedErrorRate { get; set; } = 0.20;
        public int MaxHealthyLatencyMs { get; set; } = 150;
        public int MaxDegradedLatencyMs { get; set; } = 400;

        public ServiceHealth Evaluate(ServiceMetrics metrics)
        {
            if (metrics.TotalRequests == 0)
                return ServiceHealth.Healthy;

            bool errorRateHealthy = metrics.ErrorRate <= MaxHealthyErrorRate;
            bool errorRateDegraded = metrics.ErrorRate <= MaxDegradedErrorRate;
            bool latencyHealthy = metrics.AverageLatencyMs <= MaxHealthyLatencyMs;
            bool latencyDegraded = metrics.AverageLatencyMs <= MaxDegradedLatencyMs;

            if (errorRateHealthy && latencyHealthy)
                return ServiceHealth.Healthy;
            else if (errorRateDegraded && latencyDegraded)
                return ServiceHealth.Degraded;
            else
                return ServiceHealth.Unhealthy;
        }
    }

    // ================================
    // 6. ВАРИАНТ 13: ОЧЕРЕДЬ ЗАПРОСОВ С ОГРАНИЧЕННОЙ ЁМКОСТЬЮ
    // ================================

    public interface IRequestQueue
    {
        bool Enqueue(Request request);
        Request Dequeue();
        int QueueSize { get; }
        int DroppedRequests { get; }
        double AverageQueueTimeMs { get; }
    }

    public class BoundedRequestQueue : IRequestQueue
    {
        private readonly Queue<Request> _queue = new Queue<Request>();
        private readonly int _maxSize;
        private readonly QueuePolicy _policy;
        private int _droppedRequests = 0;
        private readonly List<double> _queueTimes = new List<double>();

        public BoundedRequestQueue(int maxSize, QueuePolicy policy = QueuePolicy.DropNewest)
        {
            _maxSize = maxSize;
            _policy = policy;
        }

        public bool Enqueue(Request request)
        {
            if (_queue.Count < _maxSize)
            {
                _queue.Enqueue(request);
                return true;
            }

            // Очередь полна - применяем политику
            _droppedRequests++;

            switch (_policy)
            {
                case QueuePolicy.DropNewest:
                    // Просто не добавляем новый запрос
                    return false;

                case QueuePolicy.DropOldest:
                    // Удаляем самый старый и добавляем новый
                    _queue.Dequeue();
                    _queue.Enqueue(request);
                    return true;

                default:
                    return false;
            }
        }

        public Request Dequeue()
        {
            return _queue.Dequeue();
        }

        public int QueueSize => _queue.Count;
        public int DroppedRequests => _droppedRequests;
        public double AverageQueueTimeMs => _queueTimes.Count == 0 ? 0 : _queueTimes.Average();

        public void RecordQueueTime(double timeMs)
        {
            _queueTimes.Add(timeMs);
        }
    }

    public enum QueuePolicy
    {
        DropNewest,
        DropOldest
    }

    public class QueuedService : IService
    {
        private readonly IService _innerService;
        private readonly IRequestQueue _queue;
        private readonly Random _random = new Random();

        public string Name => _innerService.Name;
        public int BaseLatencyMs => _innerService.BaseLatencyMs;
        public double FailureProbability => _innerService.FailureProbability;

        public QueuedService(IService innerService, int queueSize, QueuePolicy policy = QueuePolicy.DropNewest)
        {
            _innerService = innerService;
            _queue = new BoundedRequestQueue(queueSize, policy);
        }

        public Response Process(Request request)
        {
            // Пытаемся добавить запрос в очередь
            if (!_queue.Enqueue(request))
            {
                return new Response(false, 0, "QUEUE_FULL", "Request dropped - queue is full");
            }

            // Имитация времени ожидания в очереди
            int queueTime = _random.Next(5, 25);
            Thread.Sleep(queueTime); // Имитация реального времени ожидания
            ((BoundedRequestQueue)_queue).RecordQueueTime(queueTime);

            // Извлекаем запрос из очереди и обрабатываем
            var queuedRequest = _queue.Dequeue();
            return _innerService.Process(queuedRequest);
        }

        public IRequestQueue GetQueueMetrics()
        {
            return _queue;
        }
    }

    // ================================
    // 7. ГЛАВНЫЙ МОДУЛЬ (Main)
    // ================================

    public class Program
    {
        public static void Main(string[] args)
        {
            Console.WriteLine("=== Лабораторная работа №2-3: Система обработки запросов ===\n");

            // Создание сервисов с очередями
            IService fastService = new QueuedService(new FastService(), queueSize: 5, QueuePolicy.DropOldest);
            IService slowService = new QueuedService(new SlowService(), queueSize: 3, QueuePolicy.DropNewest);

            // Создание сборщика метрик
            IMetricsCollector metricsCollector = new InMemoryMetricsCollector();
            metricsCollector.RegisterService(fastService);
            metricsCollector.RegisterService(slowService);

            ServiceHealthEvaluator healthEvaluator = new ServiceHealthEvaluator();

            // Генерация запросов
            List<Request> requests = GenerateRequests(80);
            Console.WriteLine($"Сгенерировано {requests.Count} запросов\n");

            // Обработка запросов
            Random random = new Random();
            int requestCount = 0;

            foreach (var request in requests)
            {
                requestCount++;
                IService service;

                // Случайный выбор сервиса для демонстрации
                if (random.NextDouble() > 0.5)
                {
                    service = fastService;
                }
                else
                {
                    service = slowService;
                }

                // Создание запроса с правильным именем сервиса
                var processedRequest = new Request(service.Name, request.PayloadSize, request.DeadlineMs);

                try
                {
                    Response response = service.Process(processedRequest);
                    metricsCollector.Record(processedRequest, response);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Ошибка при обработке запроса: {ex.Message}");
                }

                // Периодический вывод метрик
                if (requestCount % 20 == 0)
                {
                    PrintMetrics(metricsCollector, healthEvaluator);
                    Console.WriteLine();
                }
            }

            // Финальный вывод метрик
            Console.WriteLine("=== ФИНАЛЬНЫЕ МЕТРИКИ ===");
            PrintMetrics(metricsCollector, healthEvaluator);
            PrintQueueMetrics(fastService as QueuedService, slowService as QueuedService);

            Console.WriteLine("\nНажмите любую клавишу для выхода...");
            Console.ReadKey();
        }

        private static List<Request> GenerateRequests(int count)
        {
            var requests = new List<Request>();
            var random = new Random();

            for (int i = 0; i < count; i++)
            {
                int payloadSize = random.Next(50, 500);
                int? deadline;

                // Замена тернарного оператора на if-else
                if (random.Next(0, 100) < 80)
                {
                    deadline = random.Next(100, 500);
                }
                else
                {
                    deadline = null;
                }

                requests.Add(new Request("", payloadSize, deadline));
            }

            return requests;
        }

        private static void PrintMetrics(IMetricsCollector metricsCollector, ServiceHealthEvaluator healthEvaluator)
        {
            var metrics = metricsCollector.GetCurrentMetrics();

            Console.WriteLine("┌─────────────────┬────────────┬──────────┬────────────┬────────────┬────────────┬──────────┐");
            Console.WriteLine("│ Сервис          │ Запросы    │ Успешно  │ Ошибки (%) │ Задержка   │ Макс. задер│ Состояние│");
            Console.WriteLine("│                 │ (всего)    │          │            │ (средняя)  │            │          │");
            Console.WriteLine("├─────────────────┼────────────┼──────────┼────────────┼────────────┼────────────┼──────────┤");

            foreach (var metric in metrics)
            {
                var health = healthEvaluator.Evaluate(metric);
                string healthStr;

                // Замена switch expression на обычный switch
                switch (health)
                {
                    case ServiceHealth.Healthy:
                        healthStr = "Healthy";
                        break;
                    case ServiceHealth.Degraded:
                        healthStr = "Degraded";
                        break;
                    case ServiceHealth.Unhealthy:
                        healthStr = "Unhealthy";
                        break;
                    default:
                        healthStr = "Unknown";
                        break;
                }

                Console.WriteLine($"│ {metric.ServiceName,-15} │ {metric.TotalRequests,10} │ {metric.SuccessfulRequests,8} │ {metric.ErrorRate,8:P1} │ {metric.AverageLatencyMs,8:0} ms │ {metric.MaxLatencyMs,8:0} ms │ {healthStr,-8} │");
            }

            Console.WriteLine("└─────────────────┴────────────┴──────────┴────────────┴────────────┴────────────┴──────────┘");
        }

        private static void PrintQueueMetrics(QueuedService fastService, QueuedService slowService)
        {
            Console.WriteLine("\n=== МЕТРИКИ ОЧЕРЕДЕЙ (Вариант 13) ===");
            Console.WriteLine("┌─────────────────┬──────────────┬──────────────────┬────────────────────┐");
            Console.WriteLine("│ Сервис          │ Размер очереди│ Отброшенные запр.│ Ср. время в очереди│");
            Console.WriteLine("├─────────────────┼──────────────┼──────────────────┼────────────────────┤");

            if (fastService != null)
            {
                var queue = fastService.GetQueueMetrics();
                Console.WriteLine($"│ {fastService.Name,-15} │ {queue.QueueSize,12} │ {queue.DroppedRequests,16} │ {queue.AverageQueueTimeMs,14:0.00} ms │");
            }

            if (slowService != null)
            {
                var queue = slowService.GetQueueMetrics();
                Console.WriteLine($"│ {slowService.Name,-15} │ {queue.QueueSize,12} │ {queue.DroppedRequests,16} │ {queue.AverageQueueTimeMs,14:0.00} ms │");
            }

            Console.WriteLine("└─────────────────┴──────────────┴──────────────────┴────────────────────┘");
        }
    }
}