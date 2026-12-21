// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// The bridge to Gemini Nano (ML Kit GenAI Prompt API, through AICore): a few static methods with plain parameters, so
// that the C# binding generated for them (AndroidJavaSource Bind="true") is small and does not depend on the binding
// of ML Kit. ML Kit's Java API (GenerativeModelFutures) returns ListenableFutures; their results come back through the
// handler interfaces below, which GeminiNanoBackend.cs implements.
//
// Requests are the same JSON as the iOS bridge's (iOS/Native/NTAI/NTAI.swift):
// {"messages":[{"role":"system|user|assistant","text":"..."}],"temperature":0.7,"maxTokens":200}

package com.iceteagroup.ntai;

import com.google.common.util.concurrent.ListenableFuture;
import com.google.mlkit.genai.common.DownloadCallback;
import com.google.mlkit.genai.common.FeatureStatus;
import com.google.mlkit.genai.common.GenAiException;
import com.google.mlkit.genai.common.StreamingCallback;
import com.google.mlkit.genai.prompt.Candidate;
import com.google.mlkit.genai.prompt.Content;
import com.google.mlkit.genai.prompt.GenerateContentRequest;
import com.google.mlkit.genai.prompt.GenerateContentResponse;
import com.google.mlkit.genai.prompt.Generation;
import com.google.mlkit.genai.prompt.SystemInstruction;
import com.google.mlkit.genai.prompt.java.GenerativeModelFutures;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.CancellationException;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.Executor;
import java.util.concurrent.Future;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

public final class NTAIBridge {
    /** The model's status: a FeatureStatus value (-1 when it could not be read) and the features (1 << Feature) when available. */
    public interface StatusHandler {
        void onStatus(int status, int features, String error);
    }

    /** The progress of the model download (total is 0 until the download starts) and its end. */
    public interface DownloadHandler {
        void onProgress(long downloaded, long total);

        void onComplete(boolean succeeded, String error);
    }

    /** The text of a response: the deltas while streaming, then the whole text once (or the error, or the cancellation). */
    public interface ResponseHandler {
        void onDelta(String text);

        void onComplete(String text, String error, boolean cancelled);
    }

    /** Cancels a download or a response. */
    public static final class Cancellation {
        private final Future<?> future;

        Cancellation(Future<?> future) {
            this.future = future;
        }

        public void cancel() {
            future.cancel(true);
        }
    }

    private static final Executor DIRECT = Runnable::run;
    private static GenerativeModelFutures model;

    private NTAIBridge() {
    }

    private static synchronized GenerativeModelFutures model() {
        if (model == null) {
            model = GenerativeModelFutures.from(Generation.INSTANCE.getClient());
        }
        return model;
    }

    public static void checkStatus(StatusHandler handler) {
        ListenableFuture<Integer> status;
        try {
            status = model().checkStatus();
        } catch (RuntimeException e) {
            handler.onStatus(-1, 0, message(e));
            return;
        }
        status.addListener(() -> {
            int value;
            try {
                value = status.get();
            } catch (Throwable e) {
                handler.onStatus(-1, 0, message(e));
                return;
            }
            if (value != FeatureStatus.AVAILABLE) {
                handler.onStatus(value, 0, null);
                return;
            }
            ListenableFuture<List<Integer>> features = model().getAvailableFeatures();
            features.addListener(() -> {
                int bits = 0;
                try {
                    for (Integer feature : features.get()) {
                        if (feature != null && feature >= 0 && feature < 31) {
                            bits |= 1 << feature;
                        }
                    }
                } catch (Throwable ignored) {
                    // The features are optional: the model is available all the same.
                }
                handler.onStatus(value, bits, null);
            }, DIRECT);
        }, DIRECT);
    }

    public static Cancellation download(DownloadHandler handler) {
        final long[] total = {0};
        ListenableFuture<Void> download = model().download(new DownloadCallback() {
            @Override
            public void onDownloadStarted(long bytesToDownload) {
                total[0] = bytesToDownload;
                handler.onProgress(0, bytesToDownload);
            }

            @Override
            public void onDownloadProgress(long totalBytesDownloaded) {
                handler.onProgress(totalBytesDownloaded, total[0]);
            }
        });
        download.addListener(() -> {
            try {
                download.get();
                handler.onComplete(true, null);
            } catch (CancellationException e) {
                handler.onComplete(false, null);
            } catch (Throwable e) {
                handler.onComplete(false, message(e));
            }
        }, DIRECT);
        return new Cancellation(download);
    }

    public static Cancellation respond(String requestJson, boolean stream, ResponseHandler handler) {
        GenerateContentRequest request;
        try {
            request = request(new JSONObject(requestJson));
        } catch (JSONException | RuntimeException e) {
            handler.onComplete(null, message(e), false);
            return null;
        }

        StreamingCallback deltas = stream ? handler::onDelta : null;
        ListenableFuture<GenerateContentResponse> response =
                deltas != null ? model().generateContent(request, deltas) : model().generateContent(request);
        response.addListener(() -> {
            try {
                handler.onComplete(text(response.get()), null, false);
            } catch (CancellationException e) {
                handler.onComplete(null, null, true);
            } catch (Throwable e) {
                handler.onComplete(null, message(e), false);
            }
        }, DIRECT);
        return new Cancellation(response);
    }

    private static GenerateContentRequest request(JSONObject json) throws JSONException {
        JSONArray messages = json.getJSONArray("messages");
        StringBuilder system = new StringBuilder();
        List<Content> contents = new ArrayList<>();
        for (int i = 0; i < messages.length(); i++) {
            JSONObject message = messages.getJSONObject(i);
            String role = message.optString("role", "user");
            String text = message.optString("text", "");
            if (role.equals("system")) {
                if (system.length() > 0) {
                    system.append("\n\n");
                }
                system.append(text);
            } else {
                int contentRole = role.equals("assistant") ? Content.Role.MODEL : Content.Role.USER;
                contents.add(new Content.Builder().role(contentRole).text(text).build());
            }
        }

        GenerateContentRequest.Builder builder = new GenerateContentRequest.Builder(contents);
        if (system.length() > 0) {
            builder.setSystemInstruction(new SystemInstruction(system.toString()));
        }
        if (json.has("temperature")) {
            builder.setTemperature((float) json.getDouble("temperature"));
        }
        if (json.has("maxTokens")) {
            builder.setMaxOutputTokens(json.getInt("maxTokens"));
        }
        return builder.build();
    }

    private static String text(GenerateContentResponse response) {
        List<Candidate> candidates = response.getCandidates();
        if (candidates == null || candidates.isEmpty()) {
            return "";
        }
        String text = candidates.get(0).getText();
        return text != null ? text : "";
    }

    private static String message(Throwable e) {
        if (e instanceof ExecutionException && e.getCause() != null) {
            e = e.getCause();
        }
        String message = e.getMessage();
        if (e instanceof GenAiException) {
            message = (message != null ? message : "ML Kit GenAI error") + " (error " + ((GenAiException) e).getErrorCode() + ")";
        }
        return message != null ? message : e.getClass().getName();
    }
}
