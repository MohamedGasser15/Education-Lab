import 'dart:async';
import 'dart:typed_data';
import 'package:dio/dio.dart' as dio;
import 'package:flutter_test/flutter_test.dart';
import 'package:mobile/core/services/api_client.dart';
import 'package:mobile/core/services/auth_storage_service.dart';
import 'package:mobile/core/services/locale_service.dart';
import 'package:mobile/core/utils/app_logger.dart';
import 'package:shared_preferences/shared_preferences.dart';

class _StubHttpClientAdapter implements dio.HttpClientAdapter {
  final Future<dio.ResponseBody> Function(dio.RequestOptions options, int callIndex) handler;
  int callCount = 0;

  _StubHttpClientAdapter(this.handler);

  @override
  Future<dio.ResponseBody> fetch(
    dio.RequestOptions options,
    Stream<Uint8List>? requestStream,
    Future<void>? cancelFuture,
  ) async {
    callCount++;
    return handler(options, callCount);
  }

  @override
  void close({bool force = false}) {}
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  group('AppLogger Sanitization Tests', () {
    test('sanitizes Bearer tokens in headers and strings', () {
      const input = 'Authorization: Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.e30.t-ID';
      final sanitized = AppLogger.sanitize(input);
      expect(sanitized, contains('Bearer ***REDACTED_TOKEN***'));
      expect(sanitized, isNot(contains('eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9')));
    });

    test('sanitizes sensitive json fields such as password and credit card', () {
      const input = '{"email": "user@test.com", "password": "SuperSecretPassword123", "cardNumber": "1234567890123456", "cvv": "123"}';
      final sanitized = AppLogger.sanitize(input);
      expect(sanitized, contains('"password": "***REDACTED***"'));
      expect(sanitized, contains('"cardNumber": "***REDACTED***"'));
      expect(sanitized, contains('"cvv": "***REDACTED***"'));
      expect(sanitized, isNot(contains('SuperSecretPassword123')));
      expect(sanitized, contains('"email": "user@test.com"'));
    });

    test('returns unmodified string when no sensitive patterns match', () {
      const input = '{"status": "ok", "count": 42}';
      expect(AppLogger.sanitize(input), input);
    });
  });

  group('ApiClient Logic Tests', () {
    test('initial network status is connected', () {
      expect(ApiClient.isConnected, isTrue);
      expect(ApiClient.networkStatus.value, NetworkStatus.connected);
    });

    test('clearCache empties in-memory cache without errors', () {
      expect(() => ApiClient.clearCache(), returnsNormally);
      expect(ApiClient.maxCacheEntries, 64);
    });

    test('ApiException formats message and status code', () {
      const exception = ApiException(404, 'Course not found');
      expect(exception.statusCode, 404);
      expect(exception.responseBody, 'Course not found');
      expect(exception.toString(), 'ApiException(404): Course not found');
    });

    test('Result classes Success and Failure hold data and error state', () {
      const success = Success<String>('payload');
      expect(success.data, 'payload');

      const failure = Failure<String>('Something went wrong');
      expect(failure.message, 'Something went wrong');
      expect(failure.error, isNull);
    });

    test('concurrent ensureRefreshedToken calls share single-flight future and return false without stored tokens', () async {
      final client = ApiClient();
      final results = await Future.wait([
        client.ensureRefreshedToken(),
        client.ensureRefreshedToken(),
        client.ensureRefreshedToken(),
      ]);
      expect(results, [false, false, false]);
    });

    test('evicts oldest entry when exceeding maxCacheEntries (64)', () async {
      SharedPreferences.setMockInitialValues({});
      ApiClient.clearCache();
      final client = ApiClient();
      final adapter = _StubHttpClientAdapter((options, idx) async {
        return dio.ResponseBody.fromString('{"id":$idx}', 200);
      });
      client.setHttpClientAdapterForTesting(adapter);

      for (int i = 0; i < ApiClient.maxCacheEntries + 5; i++) {
        await client.get('/items/$i', cacheDuration: const Duration(minutes: 5));
      }

      expect(ApiClient.cacheLengthForTesting, ApiClient.maxCacheEntries);
      expect(adapter.callCount, ApiClient.maxCacheEntries + 5);

      await client.get('/items/0', cacheDuration: const Duration(minutes: 5));
      expect(adapter.callCount, ApiClient.maxCacheEntries + 6);
    });

    test('deduplicates concurrent GET requests and removes failed GET from in-flight map', () async {
      SharedPreferences.setMockInitialValues({});
      ApiClient.clearCache();
      final client = ApiClient();
      final gate = Completer<void>();
      final adapter = _StubHttpClientAdapter((options, idx) async {
        if (options.path == '/dedup') {
          await gate.future;
          return dio.ResponseBody.fromString('{"ok":true}', 200);
        }
        return dio.ResponseBody.fromString('{"err":"fail"}', 500);
      });
      client.setHttpClientAdapterForTesting(adapter);

      final futures = List.generate(
        5,
        (_) => client.get('/dedup', cacheDuration: const Duration(minutes: 1)),
      );
      expect(ApiClient.inFlightCountForTesting, 1);
      gate.complete();
      final responses = await Future.wait(futures);
      expect(adapter.callCount, 1);
      expect(ApiClient.inFlightCountForTesting, 0);
      expect(responses.length, 5);

      await expectLater(
        client.get('/fail', cacheDuration: const Duration(minutes: 1)),
        throwsA(isA<ApiException>()),
      );
      expect(ApiClient.inFlightCountForTesting, 0);
    });

    test('logout and account switch isolate cache and block stale in-flight GETs', () async {
      SharedPreferences.setMockInitialValues({});
      ApiClient.clearCache();
      final client = ApiClient();
      final staleGate = Completer<void>();
      final adapter = _StubHttpClientAdapter((options, idx) async {
        if (idx == 1) {
          await staleGate.future;
          return dio.ResponseBody.fromString('{"user":"userA"}', 200);
        }
        return dio.ResponseBody.fromString('{"user":"userB"}', 200);
      });
      client.setHttpClientAdapterForTesting(adapter);

      final staleFuture = client.get('/me', cacheDuration: const Duration(minutes: 5));
      final epochBefore = ApiClient.sessionEpochForTesting;

      await AuthStorageService.logout();
      expect(ApiClient.sessionEpochForTesting, greaterThan(epochBefore));

      staleGate.complete();
      await staleFuture;
      expect(ApiClient.cacheLengthForTesting, 0);

      final userBResponse = await client.get('/me', cacheDuration: const Duration(minutes: 5));
      expect(userBResponse['user'], 'userB');
      expect(adapter.callCount, 2);
    });

    test('cache keys isolate by headers/language and POST invalidates cache without retrying', () async {
      SharedPreferences.setMockInitialValues({});
      ApiClient.clearCache();
      LocaleService.cachedLanguageCode = 'en';
      final client = ApiClient();
      final adapter = _StubHttpClientAdapter((options, idx) async {
        if (options.method == 'POST') {
          throw dio.DioException.connectionError(
            requestOptions: options,
            reason: 'network down',
          );
        }
        return dio.ResponseBody.fromString('{"call":$idx}', 200);
      });
      client.setHttpClientAdapterForTesting(adapter);

      final r1 = await client.get('/courses', headers: {'X-Currency': 'USD'}, cacheDuration: const Duration(minutes: 5));
      final r2 = await client.get('/courses', headers: {'X-Currency': 'EGP'}, cacheDuration: const Duration(minutes: 5));
      expect(r1['call'], 1);
      expect(r2['call'], 2);

      final countBeforePost = adapter.callCount;
      await expectLater(client.post('/checkout', body: {'courseId': 1}), throwsA(anything));
      expect(adapter.callCount, countBeforePost + 1);
    });
  });
}
