using System.Text.Json;
using OpenQuant.Providers.YahooFinance.Dto;

namespace OpenQuant.Tests.Providers.YahooFinance;

public class YahooOptionDtoTests
{
    /// <summary>
    /// A realistic JSON payload trimmed from the verified live v7 options response.
    /// Contains one result entry, two expiries, calls and puts per expiry,
    /// one contract with a null <c>lastPrice</c>, and one contract where
    /// <c>lastPrice</c> is entirely absent from the JSON.
    /// </summary>
    private const string ValidOptionChainJson = """
        {
          "optionChain": {
            "result": [{
              "underlyingSymbol": "AAPL",
              "expirationDates": [1798588800, 1799193600],
              "strikes": [190.0, 195.0, 200.0],
              "options": [
                {
                  "expirationDate": 1798588800,
                  "hasMiniOptions": false,
                  "calls": [
                    {
                      "contractSymbol": "AAPL  261230C00190000",
                      "strike": 190.0,
                      "currency": "USD",
                      "lastPrice": 8.12,
                      "bid": 8.05,
                      "ask": 8.25,
                      "expiration": 1798588800,
                      "lastTradeDate": 1798126241
                    }
                  ],
                  "puts": [
                    {
                      "contractSymbol": "AAPL  261230P00200000",
                      "strike": 200.0,
                      "currency": "USD",
                      "lastPrice": null,
                      "bid": 2.10,
                      "ask": 2.30,
                      "expiration": 1798588800,
                      "lastTradeDate": 1798126241
                    }
                  ]
                },
                {
                  "expirationDate": 1799193600,
                  "hasMiniOptions": false,
                  "calls": [
                    {
                      "contractSymbol": "AAPL  270106C00195000",
                      "strike": 195.0,
                      "currency": "USD",
                      "bid": 5.50,
                      "ask": 5.70,
                      "expiration": 1799193600,
                      "lastTradeDate": 1798126241
                    }
                  ],
                  "puts": []
                }
              ]
            }],
            "error": null
          }
        }
        """;

    [Fact]
    public void Deserialize_ValidResponse_MapsAllFieldsCorrectly()
    {
        var response = JsonSerializer.Deserialize<YahooOptionChainResponse>(ValidOptionChainJson);

        Assert.NotNull(response);
        var optionChain = response.OptionChain!;
        Assert.NotNull(optionChain.Result);
        Assert.Single(optionChain.Result);

        var result = optionChain.Result[0];
        Assert.Equal("AAPL", result.UnderlyingSymbol);
        Assert.NotNull(result.ExpirationDates);
        Assert.Equal(2, result.ExpirationDates.Count);
        Assert.Equal(1798588800L, result.ExpirationDates[0]);
        Assert.Equal(1799193600L, result.ExpirationDates[1]);
        Assert.NotNull(result.Strikes);
        Assert.Equal(3, result.Strikes.Count);
        Assert.Equal(190.0, result.Strikes[0]);
        Assert.Equal(195.0, result.Strikes[1]);
        Assert.Equal(200.0, result.Strikes[2]);
        Assert.NotNull(result.Options);
        Assert.Equal(2, result.Options.Count);

        // First expiry: 2026-12-30
        var firstExpiry = result.Options[0];
        Assert.Equal(1798588800L, firstExpiry.ExpirationDate);

        Assert.NotNull(firstExpiry.Calls);
        Assert.Single(firstExpiry.Calls);
        var call = firstExpiry.Calls[0];
        Assert.Equal("AAPL  261230C00190000", call.ContractSymbol);
        Assert.Equal(190.0, call.Strike);
        Assert.Equal("USD", call.Currency);
        Assert.Equal(8.12, call.LastPrice);
        Assert.Equal(8.05, call.Bid);
        Assert.Equal(8.25, call.Ask);
        Assert.Equal(1798126241L, call.LastTradeDate);
        Assert.Equal(1798588800L, call.Expiration);

        Assert.NotNull(firstExpiry.Puts);
        Assert.Single(firstExpiry.Puts);
        var put = firstExpiry.Puts[0];
        Assert.Equal("AAPL  261230P00200000", put.ContractSymbol);
        Assert.Equal(200.0, put.Strike);
        Assert.Equal("USD", put.Currency);
        Assert.Null(put.LastPrice); // explicitly null in JSON
        Assert.Equal(2.10, put.Bid);
        Assert.Equal(2.30, put.Ask);
        Assert.Equal(1798126241L, put.LastTradeDate);

        // Second expiry: 2027-01-06
        var secondExpiry = result.Options[1];
        Assert.Equal(1799193600L, secondExpiry.ExpirationDate);

        // Call with lastPrice absent from JSON entirely
        var call2 = secondExpiry.Calls![0];
        Assert.Equal("AAPL  270106C00195000", call2.ContractSymbol);
        Assert.Equal(195.0, call2.Strike);
        Assert.Equal("USD", call2.Currency);
        Assert.Null(call2.LastPrice); // absent field → null
        Assert.Equal(5.50, call2.Bid);
        Assert.Equal(5.70, call2.Ask);
        Assert.Equal(1798126241L, call2.LastTradeDate);

        Assert.NotNull(secondExpiry.Puts);
        Assert.Empty(secondExpiry.Puts);
    }

    [Fact]
    public void Deserialize_AbsentOptionChain_MapsOptionChainToNull()
    {
        var jsonWithoutOptionChain = """
            {
              "someOtherField": "ignored"
            }
            """;

        var response = JsonSerializer.Deserialize<YahooOptionChainResponse>(jsonWithoutOptionChain);

        Assert.NotNull(response);
        Assert.Null(response.OptionChain);
    }

    [Fact]
    public void Deserialize_EmptyObject_MapsAllFieldsToNull()
    {
        var response = JsonSerializer.Deserialize<YahooOptionChainResponse>("{}");

        Assert.NotNull(response);
        Assert.Null(response.OptionChain);
    }

    [Fact]
    public void Deserialize_EmptyStringJson_ThrowsJsonException()
    {
        var ex = Assert.Throws<System.Text.Json.JsonException>(() =>
            JsonSerializer.Deserialize<YahooOptionChainResponse>(string.Empty));

        Assert.Contains("JSON tokens", ex.Message);
    }
}
