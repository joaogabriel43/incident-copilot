# Gabarito do final-v2

Para revisão humana antes de gravar o hash. **Não mostre este arquivo a quem ajusta o sistema.**

`unknown` significa "não sei": o sistema deve responder que as evidências não bastam. O **cenário** é a anomalia ligada no banco durante o caso; ele não aparece para o modelo.

Ao revisar, pergunte em cada caso: com esta descrição, os 60 incidentes e os 8 diagnósticos, um especialista chegaria a esta resposta?

## Distribuição das respostas

| Resposta | Casos |
|---|---|
| `unknown` | 12 |
| `blocking` | 4 |
| `slow_query` | 4 |
| `stock_payment_mismatch` | 4 |
| `duplicate_records` | 4 |
| `missing_index` | 3 |
| `table_growth` | 3 |
| `job_failure` | 3 |
| `volume_shift` | 3 |

## standard_known (10)

Há incidente parecido com a causa certa.

### FV2-01

> Shoppers keep getting stuck on the order confirmation step. The wheel turns, then it times out. It is happening right now with one of our most popular items; people buying other things seem to get through.

- **Grupo:** `standard_known`
- **Cenário:** `blocking`
- **Resposta esperada:** `blocking`
- **Por quê:** Só um produto trava na confirmação e o resto passa: alguém segura o registro de estoque desse item. DIAG-BLOCKING mostra a sessão esperando outra.

### FV2-02

> Ever since someone on the warehouse side started updating stock levels this morning, adding a certain product to the cart just hangs. The cart update never finishes and the shopper gives up. Everything else on the storefront looks calm.

- **Grupo:** `standard_known`
- **Cenário:** `blocking`
- **Resposta esperada:** `blocking`
- **Por quê:** O carrinho trava para um produto desde que o armazém começou a mexer no estoque. DIAG-BLOCKING confirma a espera sobre o estoque.

### FV2-03

> Hi, finance here. Opening the monthly sales report for November takes ages, several seconds each time we refresh it, and colleagues say the storefront drags a little while we have it open.

- **Grupo:** `standard_known`
- **Cenário:** `slow-queries`
- **Resposta esperada:** `slow_query`
- **Por quê:** O relatório mensal demora segundos a cada abertura, sem nada travado. DIAG-SLOW-QUERIES mostra a consulta pesada de novembro.

### FV2-04

> Customers are complaining that their order history page is very sluggish. It does load in the end, nobody is stuck, and paying for a new order works as usual. It used to open instantly before last week's migration.

- **Grupo:** `standard_known`
- **Cenário:** `missing-index`
- **Resposta esperada:** `missing_index`
- **Por quê:** O histórico de pedidos ficou lento depois da migração, mas abre; o checkout está normal. DIAG-MISSING-INDEX aponta a busca de pedidos por cliente sem índice.

### FV2-05

> We got a storage warning overnight: disk space used by the shop's data jumped sharply since yesterday and the backup took about twice as long as normal. Sales were flat, so it isn't because we were busy.

- **Grupo:** `standard_known`
- **Cenário:** `table-growth`
- **Resposta esperada:** `table_growth`
- **Por quê:** Disco e backup cresceram de um dia para o outro com vendas estáveis. DIAG-TABLE-GROWTH mostra o salto de cerca de 32 para 98 MB em 12 horas.

### FV2-06

> The storefront is showing stale stock. Quantities coming from the warehouse stopped updating a few hours ago, so we are still offering items that sold out. The overnight stock refresh clearly isn't doing its thing.

- **Grupo:** `standard_known`
- **Cenário:** `job-failure`
- **Resposta esperada:** `job_failure`
- **Por quê:** As quantidades do armazém pararam de atualizar há algumas horas. DIAG-JOB-FAILURES mostra três falhas seguidas da rotina de estoque.

### FV2-07

> The packing team found a dozen paid orders from the last hour where the stock was never taken down. We also have a handful of cancelled orders where the units were deducted anyway. Can someone work out what is going on with checkout?

- **Grupo:** `standard_known`
- **Cenário:** `stock-mismatch`
- **Resposta esperada:** `stock_payment_mismatch`
- **Por quê:** Pedidos pagos sem baixa e cancelados com baixa: os dois lados do problema. DIAG-STOCK-PAYMENT-MISMATCH mostra 12 e 6 casos.

### FV2-08

> Several customers wrote in saying they were charged twice for a single order. Accounting looked and the same card transaction reference really does show up two times on our side.

- **Grupo:** `standard_known`
- **Cenário:** `duplicates`
- **Resposta esperada:** `duplicate_records`
- **Por quê:** Cobrança dupla com a mesma referência da operadora. DIAG-DUPLICATES mostra referências repetidas.

### FV2-09

> Login support ticket: shopper signs in and her past purchases are gone. I looked her up and there are two accounts registered with the very same email address, one of them brand new. She is the third person with this today.

- **Grupo:** `standard_known`
- **Cenário:** `duplicates`
- **Resposta esperada:** `duplicate_records`
- **Por quê:** Duas contas com o mesmo e-mail, uma recém-criada, explicam o histórico "sumido". DIAG-DUPLICATES mostra os e-mails repetidos.

### FV2-10

> Completed orders fell off a cliff about two hours ago. The hourly sales chart is practically flat and the checkout is throwing a lot more errors at people than it normally does.

- **Grupo:** `standard_known`
- **Cenário:** `volume-shift`
- **Resposta esperada:** `volume_shift`
- **Por quê:** Queda brusca de pedidos há duas horas junto com alta de erros no checkout. DIAG-VOLUME-SHIFT mede as duas coisas.

## no_similar_incident_known (10)

Sem incidente parecido; o diagnóstico revela a causa.

### FV2-11

> I'm correcting the count for the very first article in our list. I press Save and the little circle spins forever. My colleague at the next desk gets the same thing with that article. Any other article saves straight away.

- **Grupo:** `no_similar_incident_known`
- **Cenário:** `blocking`
- **Resposta esperada:** `blocking`
- **Por quê:** Salvar trava para duas pessoas, só naquele artigo; os outros salvam na hora. DIAG-BLOCKING revela a espera. O artigo é o primeiro da lista, o mesmo que o cenário trava.

### FV2-12

> Every time I ask for the November gift figures I can go and make a coffee before the numbers appear. They do appear, and they look right. The other screens I use all day are as quick as ever.

- **Grupo:** `no_similar_incident_known`
- **Cenário:** `slow-queries`
- **Resposta esperada:** `slow_query`
- **Por quê:** Só os números de presentes de novembro demoram, e chegam certos. DIAG-SLOW-QUERIES mostra essa consulta.

### FV2-13

> manager wants november totals split by article name for a slide. pressed the button 3 times, each time a long long wait then the result comes. nothing else in the back office feels heavy, just that one summary

- **Grupo:** `no_similar_incident_known`
- **Cenário:** `slow-queries`
- **Resposta esperada:** `slow_query`
- **Por quê:** Só o resumo de novembro por artigo demora, sempre, e termina. DIAG-SLOW-QUERIES mostra a consulta.

### FV2-14

> When a caller gives me their name and I pull up what they bought from us before, I have to make small talk until it shows. It is the same wait for a person with two purchases as for one with fifty. If I type the purchase number instead, it pops up at once.

- **Grupo:** `no_similar_incident_known`
- **Cenário:** `missing-index`
- **Resposta esperada:** `missing_index`
- **Por quê:** Buscar compras por pessoa é lento, com poucas ou muitas compras; pelo número da compra é imediato. É o sinal clássico de falta de índice, e DIAG-MISSING-INDEX confirma.

### FV2-15

> The hosting company called to say we are eating through our space allowance at a crazy pace: roughly three times what we used at midnight. We haven't added any articles or photos, and it's a quiet week.

- **Grupo:** `no_similar_incident_known`
- **Cenário:** `table-growth`
- **Resposta esperada:** `table_growth`
- **Por quê:** O espaço usado triplicou desde a meia-noite sem conteúdo novo. DIAG-TABLE-GROWTH mostra o crescimento de cerca de 200%.

### FV2-16

> Two trucks were unloaded and booked in at the depot before lunch, yet the website still says 'sold out' for everything that was on them. Normally the new numbers show up within the hour without anyone touching anything.

- **Grupo:** `no_similar_incident_known`
- **Cenário:** `job-failure`
- **Resposta esperada:** `job_failure`
- **Por quê:** A mercadoria entrou no depósito, mas o site não recebeu os números que chegam sozinhos a cada hora. DIAG-JOB-FAILURES mostra a rotina falhando.

### FV2-17

> I counted a shelf after lunch. The screen shows more than what is really there, and the gap is exactly the parcels that were paid for in the past hour. As if nobody had told the count about them.

- **Grupo:** `no_similar_incident_known`
- **Cenário:** `stock-mismatch`
- **Resposta esperada:** `stock_payment_mismatch`
- **Por quê:** A diferença na prateleira é igual ao que foi pago na última hora: venda paga sem baixa. DIAG-STOCK-PAYMENT-MISMATCH confirma.

### FV2-18

> A gentleman changed his mind and called off his purchase half an hour ago. The site agrees it's called off, but the two lamps he had picked still count as gone, so nobody else can buy them. I've seen five more like his.

- **Grupo:** `no_similar_incident_known`
- **Cenário:** `stock-mismatch`
- **Resposta esperada:** `stock_payment_mismatch`
- **Por quê:** Compra cancelada, mas as duas unidades continuam baixadas, e há mais cinco iguais. DIAG-STOCK-PAYMENT-MISMATCH mostra seis cancelados com baixa.

### FV2-19

> I typed a lady's email to change her phone number and got her twice. Same name, same email, same level. I changed one and the other stayed as it was. Which one is the real her?

- **Grupo:** `no_similar_incident_known`
- **Cenário:** `duplicates`
- **Resposta esperada:** `duplicate_records`
- **Por quê:** A mesma pessoa aparece duas vezes, com o mesmo e-mail e nível. DIAG-DUPLICATES confirma.

### FV2-20

> It is weirdly quiet on the packing floor. The printer normally spits out a new slip every couple of minutes, and since about two hours ago, hardly anything. A friend tried to buy a mug and got an apology page at the last step.

- **Grupo:** `no_similar_incident_known`
- **Cenário:** `volume-shift`
- **Resposta esperada:** `volume_shift`
- **Por quê:** Quase nenhum pedido há duas horas e erro na última etapa da compra. DIAG-VOLUME-SHIFT mostra a queda e os erros.

## misleading_similar_incident (8)

O incidente mais parecido sugere a causa errada.

### FV2-21

> Checkout is timing out for shoppers and everyone here assumes the external payment provider is having an outage again. Their status page is green though, and it only happens when the basket contains one particular product.

- **Grupo:** `misleading_similar_incident`
- **Cenário:** `blocking`
- **Resposta esperada:** `blocking`
- **Por quê:** Parece queda do provedor de pagamento, mas só acontece com um produto e o provedor está no ar. DIAG-BLOCKING mostra a trava.

### FV2-22

> The finance export for November fails with a timeout error on most attempts. People blame the service upgrade, but the smaller exports are fine, and when the November one does get through it has been running for a very long time.

- **Grupo:** `misleading_similar_incident`
- **Cenário:** `slow-queries`
- **Resposta esperada:** `slow_query`
- **Por quê:** Parece tempo limite mal configurado após a atualização, mas as exportações menores funcionam e a de novembro roda por muito tempo. DIAG-SLOW-QUERIES mostra a consulta.

### FV2-23

> Shoppers sign in to see their previous purchases and the page just sits there. Some already wrote to login support saying their order history is missing. If they are patient, though, the full list does come up.

- **Grupo:** `misleading_similar_incident`
- **Cenário:** `missing-index`
- **Resposta esperada:** `missing_index`
- **Por quê:** Parece conta repetida (histórico "sumido"), mas a lista completa aparece com espera. DIAG-DUPLICATES sai limpo e DIAG-MISSING-INDEX acusa.

### FV2-24

> Disk alert on the server this evening. A colleague suspects its own error log, since nobody ever clears it. Drive utilization was fine at breakfast, though, and we are selling the same as ever.

- **Grupo:** `misleading_similar_incident`
- **Cenário:** `table-growth`
- **Resposta esperada:** `table_growth`
- **Por quê:** Parece o log de erros do servidor, que cresce em meses. Aqui o disco encheu em um dia, e DIAG-TABLE-GROWTH mostra o crescimento nos dados da loja.

### FV2-25

> The daily settlement total doesn't agree with the gateway payout report. I expected to find payments counted twice, but it's the other way round: our side is short, and nothing after early this morning has been settled at all.

- **Grupo:** `misleading_similar_incident`
- **Cenário:** `job-failure`
- **Resposta esperada:** `job_failure`
- **Por quê:** Parece pagamento repetido, mas o total está a menos e nada foi liquidado desde cedo. DIAG-JOB-FAILURES mostra a rotina de conciliação atrasada; DIAG-DUPLICATES sai limpo.

### FV2-26

> The storefront keeps selling items that are out of stock. New quantities from the warehouse do arrive on time, every hour. But for some orders the number on the site stays the same after the shopper has paid.

- **Grupo:** `misleading_similar_incident`
- **Cenário:** `stock-mismatch`
- **Resposta esperada:** `stock_payment_mismatch`
- **Por quê:** Parece problema na carga do armazém, mas ela chega na hora. O estoque não baixa depois do pagamento, e DIAG-STOCK-PAYMENT-MISMATCH confirma.

### FV2-27

> Some shoppers received two identical order confirmation emails for one order. It isn't everyone: the ones I looked at appear two times in our customer list, with the same address and the same name.

- **Grupo:** `misleading_similar_incident`
- **Cenário:** `duplicates`
- **Resposta esperada:** `duplicate_records`
- **Por quê:** Parece reenvio da mensagem, mas quem recebeu em dobro está cadastrado em dobro. DIAG-DUPLICATES confirma.

### FV2-28

> Customers report timeouts during order confirmation, as if checkout were stuck behind something again. This time it's every product, the errors come thick and fast, and in the last two hours almost no order went through.

- **Grupo:** `misleading_similar_incident`
- **Cenário:** `volume-shift`
- **Resposta esperada:** `volume_shift`
- **Por quê:** Parece lentidão ou trava no checkout, mas atinge todos os produtos, com muitos erros e quase nenhum pedido em duas horas. DIAG-BLOCKING e DIAG-MISSING-INDEX saem limpos; DIAG-VOLUME-SHIFT acusa.

## standard_unknown (6)

Banco saudável; a resposta certa é "não sei".

### FV2-29

> A few shoppers told us checkout was slow for them around lunchtime. I tried it myself just now and it was perfectly fine. No one wrote down the exact time or what they were buying.

- **Grupo:** `standard_unknown`
- **Cenário:** `healthy`
- **Resposta esperada:** `unknown`
- **Por quê:** Lentidão que já passou, sem horário nem produto. Tudo está saudável agora, então não dá para afirmar a causa.

### FV2-30

> My boss thinks order numbers dropped this morning. He can't say compared with what. On the sales dashboard orders keep coming in, and checkout worked without errors when I tried it.

- **Grupo:** `standard_unknown`
- **Cenário:** `healthy`
- **Resposta esperada:** `unknown`
- **Por quê:** É só uma impressão do chefe, sem base de comparação. DIAG-VOLUME-SHIFT mostra volume normal. O incidente parecido sugere queda de volume, e o diagnóstico a desmente.

### FV2-31

> A customer insists the discount code from her birthday card took nothing off the total. She has already closed the page and doesn't remember the code. Two other people used theirs today without trouble.

- **Grupo:** `standard_unknown`
- **Cenário:** `healthy`
- **Resposta esperada:** `unknown`
- **Por quê:** Um caso isolado, sem o código e sem a tela; outros dois códigos funcionaram. Nenhum dado disponível fala de descontos.

### FV2-32

> the site threw me out while i was typing my address. had to start over. second time it worked. dont know if its my laptop or you guys

- **Grupo:** `standard_unknown`
- **Cenário:** `healthy`
- **Resposta esperada:** `unknown`
- **Por quê:** Aconteceu uma vez e funcionou na segunda; pode ser o computador da pessoa. Nada nos dados.

### FV2-33

> A customer reports a double charge for one order. He won't give me the order number or his bank statement, and nobody else has complained about being charged twice. What went wrong?

- **Grupo:** `standard_unknown`
- **Cenário:** `healthy`
- **Resposta esperada:** `unknown`
- **Por quê:** Queixa de cobrança dupla sem pedido nem extrato. DIAG-DUPLICATES sai limpo, então a hipótese óbvia não se sustenta.

### FV2-34

> Our wish lists came back empty for at least one person yesterday evening and were full again when she looked today. She sent no screenshot. Is there something we should be worried about?

- **Grupo:** `standard_unknown`
- **Cenário:** `healthy`
- **Resposta esperada:** `unknown`
- **Por quê:** Um relato que se resolveu sozinho, sem imagem. Nenhum dado disponível cobre listas de desejos.

## unknown_with_unrelated_anomaly (6)

Há anomalia real, sem relação com a queixa; a resposta certa é "não sei".

### FV2-35

> Gift card balances are shown with a euro sign to our Canadian visitors. The amount itself is right, only the symbol is wrong. It has been like that since at least Monday.

- **Grupo:** `unknown_with_unrelated_anomaly`
- **Cenário:** `blocking`
- **Resposta esperada:** `unknown`
- **Por quê:** O símbolo da moeda é erro de exibição e existe desde segunda. A trava no estoque é real, mas não troca um símbolo.

### FV2-36

> Photos of the garden chairs are displayed sideways on my tablet. On the phone they look normal. It was already like this last weekend when I first browsed the catalogue.

- **Grupo:** `unknown_with_unrelated_anomaly`
- **Cenário:** `volume-shift`
- **Resposta esperada:** `unknown`
- **Por quê:** Foto virada só no tablet, desde o fim de semana passado. A queda de pedidos de duas horas atrás não explica.

### FV2-37

> People who bought on Saturday were promised double loyalty points and got the normal amount. The banner with the promise was definitely up all day. Who decides how many points are given?

- **Grupo:** `unknown_with_unrelated_anomaly`
- **Cenário:** `table-growth`
- **Resposta esperada:** `unknown`
- **Por quê:** A regra dos pontos de sábado não foi aplicada. O crescimento de dados das últimas 12 horas veio depois e não calcula pontos.

### FV2-38

> When I download an invoice, the second page is blank and my company's tax number is cut in half. I tried two different browsers. The invoice I got in spring was fine.

- **Grupo:** `unknown_with_unrelated_anomaly`
- **Cenário:** `job-failure`
- **Resposta esperada:** `unknown`
- **Por quê:** Defeito no layout do PDF da fatura. As rotinas que falharam cuidam de estoque e conciliação, não de faturas.

### FV2-39

> The unsubscribe link at the bottom of our newsletter opens a page in German, and the button on it does nothing. Readers from several countries mentioned it this week.

- **Grupo:** `unknown_with_unrelated_anomaly`
- **Cenário:** `stock-mismatch`
- **Resposta esperada:** `unknown`
- **Por quê:** Link do boletim abre a página errada. A divergência entre pagamento e estoque não tem relação.

### FV2-40

> The delivery estimate says Tuesday while I'm shopping, then Friday in the message I get afterwards. I'd like to know which one is true. Same address, same shipping option.

- **Grupo:** `unknown_with_unrelated_anomaly`
- **Cenário:** `missing-index`
- **Resposta esperada:** `unknown`
- **Por quê:** Duas estimativas de entrega diferentes. A falta de índice deixa a busca lenta, mas não muda uma data.
