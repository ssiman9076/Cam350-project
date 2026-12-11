# 이 저장소에서 일할 때

- 설계 기준은 기초 사양서 v1.0: https://claude.ai/artifact/JvCXwg9baQ4WdLDaKnmQVS . 데이터 모델·프로토콜·작업 모델을 바꾸면 사양서 변경 기록에도 남긴다.
- 빌드: .NET 10 SDK. 작업 공간에 없으면 `curl -sSL -o /tmp/dotnet-install.sh https://dot.net/v1/dotnet-install.sh && bash /tmp/dotnet-install.sh --channel 10.0 --install-dir /root/.dotnet` 후 `export PATH=/root/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1`.
- 커밋 전: `dotnet build -c Release` 경고 0, `dotnet test` 전부 통과.
- 규칙
  - 좌표는 항상 내부 정수 단위(`Units`, 1 = 0.01nm). 기하 판단은 정수로.
  - 원호는 원호로 저장·출력. 계산 때만 `ArcMath` 허용 오차 기준으로 나눈다.
  - 같은 입력 → 같은 출력. 무작위·시계를 계산에 쓰지 않는다.
  - 모든 기능은 왕복 시험(도형 같음 + XOR 0) 또는 답을 아는 면적 시험을 함께 넣는다.
  - 사용자에게 보이는 메시지·주석은 한국어.
