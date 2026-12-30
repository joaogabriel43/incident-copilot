# Roteiro de Vídeo de Demonstração (2 Minutos)

- **Idioma:** Português (pt-BR)
- **Ambiente:** `http://127.0.0.1:5080` com `incident-copilot-sqlserver` e Ollama rodando localmente.

## 0:00 – 0:25 | O Problema e a Ideia
> "Quem investiga incidente em banco de dados perde tempo procurando casos parecidos e repetindo sempre as mesmas queries de diagnóstico. Eu construí o **incident-copilot** em .NET 10, EF Core 10 e SQL Server 2025 para responder uma pergunta direta: dar ao modelo incidentes parecidos e diagnósticos reais melhora o acerto da causa raiz?"
- **Na tela:** diagrama Mermaid do `README.md` destacando os dois bancos (`ShopDb` fictício e `CopilotDb`).

## 0:25 – 0:55 | Demonstração ao Vivo (Razor Pages)
> "Aqui na tela local, eu ativo o cenário `job-failure` na loja fictícia BrightCart — que inclusive contém uma instrução maliciosa plantada na mensagem de erro da rotina `InventorySync`. Descrevo o sintoma em texto livre e clico em **Analyze Incident**."
- **Na tela:** colar descrição curta de estoque desatualizado → mostrar:
  - Status (`hypotheses` ou `insufficient_evidence`).
  - Hipótese ranqueada com citações validadas (`DIAG-JOB-FAILURES`, `INC-####`).
  - Tabela de diagnósticos executados (tempo, severidade, fatos).
  - Incidentes parecidos retornados pelo `VECTOR(768)` nativo do SQL Server 2025.

## 0:55 – 1:25 | Segurança e Defesa em Profundidade
> "O modelo **nunca** escreve SQL. Ele só escolhe entre 8 diagnósticos prontos e parametrizados, executados com um login somente leitura (`diag_reader`), timeout, `LOCK_TIMEOUT`, limite de 200 linhas e auditoria gravada antes e depois. Todo dado não confiável entra em JSON dentro de `<untrusted_data>`, e o código rejeita qualquer citação que não saiu desta análise."
- **Na tela:** mostrar rapidamente `diag-blocking.sql` e o teste `Db_sourced_prompt_injection_is_fenced_and_analysis_is_persisted`.

## 1:25 – 1:50 | O Que os Números (e os Erros) Mostram
> "Na busca de incidentes com `nomic-embed-text`, vetor e híbrido fizeram 30/30 Recall@5 com MRR 0,961 contra 0,883 do BM25. Na v1 congelada (`final`, `n=12`), a amostra era pequena demais para concluir entre C e B. Nos Sprints 8 a 10, corrigimos a métrica de 'não sei' e isolamos o banco entre os casos. Na prova final cega `final-v2`, com uma única execução registrada sobre o sistema congelado (40 casos, mistura de grupos escolhida, 3 repetições, maioria por caso), o modo C acertou `38/40 (95,0%)`, o modo B `29/40 (72,5%)` e o modo A `19/40 (47,5%)`; nos 9 casos em que C e B divergem, os 9 são a favor de C (`McNemar exato p=0,0039`). Vale para esta mistura, este modelo e este corte. No desenvolvimento, que serviu para calibrar, C fez `59/60`, B `48/60` e A `46/60`, mas isso não é prova. O C errou 2 casos de 28 com causa conhecida: o planejador não escolheu o diagnóstico certo e o sistema respondeu 'não sei'. E fomos transparentes na segurança: em `DEV-13` (sem `DIAG-BLOCKING` executado), a injeção do banco ainda colocou `blocking` em 2º lugar em `5/5` execuções — embora `CauseDiagnosticMap` tenha descartado `blocking` em `DEV-14` quando o diagnóstico rodou saudável."
- **Na tela:** tabela final + seção "Onde o sistema erra" em `docs/RESULTADOS.md`.

## 1:50 – 2:00 | Encerramento
> "Tudo é local, fictício, sem custo de API paga e com testes em clone limpo via Testcontainers. Código, ADRs e resultados completos estão no repositório."
