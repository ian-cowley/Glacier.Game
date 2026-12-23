namespace Glacier.Game.Rendering;

using System;
using System.Runtime.InteropServices;
using System.Text;
using Glacier.Desktop.Windowing;
using Glacier.Game.Kernels;

public sealed unsafe partial class GpuMeshInstancedRenderer
{
    private const int VkFramesInFlight = 2;
    private const int VK_FORMAT_D32_SFLOAT = 126;
    private const int VK_FORMAT_R8G8B8A8_UNORM = 37;

    private delegate* unmanaged<IntPtr, byte*, IntPtr> _vkGetDeviceProcAddr;
    private delegate* unmanaged<IntPtr, int> _vkDeviceWaitIdle;
    private delegate* unmanaged<IntPtr, VkPhysicalDeviceMemoryProperties*, void> _vkGetPhysicalDeviceMemoryProperties;
    private delegate* unmanaged<IntPtr, VkBufferCreateInfo*, IntPtr, out ulong, int> _vkCreateBuffer;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyBuffer;
    private delegate* unmanaged<IntPtr, ulong, out VkMemoryRequirements, void> _vkGetBufferMemoryRequirements;
    private delegate* unmanaged<IntPtr, VkMemoryAllocateInfo*, IntPtr, out ulong, int> _vkAllocateMemory;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkFreeMemory;
    private delegate* unmanaged<IntPtr, ulong, ulong, ulong, int> _vkBindBufferMemory;
    private delegate* unmanaged<IntPtr, ulong, ulong, ulong, uint, out void*, int> _vkMapMemory;
    private delegate* unmanaged<IntPtr, ulong, void> _vkUnmapMemory;
    private delegate* unmanaged<IntPtr, VkImageCreateInfo*, IntPtr, out ulong, int> _vkCreateImage;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyImage;
    private delegate* unmanaged<IntPtr, ulong, out VkMemoryRequirements, void> _vkGetImageMemoryRequirements;
    private delegate* unmanaged<IntPtr, ulong, ulong, ulong, int> _vkBindImageMemory;
    private delegate* unmanaged<IntPtr, VkImageViewCreateInfo*, IntPtr, out ulong, int> _vkCreateImageView;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyImageView;
    private delegate* unmanaged<IntPtr, VkSamplerCreateInfo*, IntPtr, out ulong, int> _vkCreateSampler;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroySampler;
    private delegate* unmanaged<IntPtr, VkShaderModuleCreateInfo*, IntPtr, out ulong, int> _vkCreateShaderModule;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyShaderModule;
    private delegate* unmanaged<IntPtr, VkDescriptorSetLayoutCreateInfo*, IntPtr, out ulong, int> _vkCreateDescriptorSetLayout;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyDescriptorSetLayout;
    private delegate* unmanaged<IntPtr, VkPipelineLayoutCreateInfo*, IntPtr, out ulong, int> _vkCreatePipelineLayout;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyPipelineLayout;
    private delegate* unmanaged<IntPtr, VkRenderPassCreateInfo*, IntPtr, out ulong, int> _vkCreateRenderPass;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyRenderPass;
    private delegate* unmanaged<IntPtr, ulong, uint, VkGraphicsPipelineCreateInfo*, IntPtr, out ulong, int> _vkCreateGraphicsPipelines;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyPipeline;
    private delegate* unmanaged<IntPtr, VkDescriptorPoolCreateInfo*, IntPtr, out ulong, int> _vkCreateDescriptorPool;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyDescriptorPool;
    private delegate* unmanaged<IntPtr, VkDescriptorSetAllocateInfo*, ulong*, int> _vkAllocateDescriptorSets;
    private delegate* unmanaged<IntPtr, uint, VkWriteDescriptorSet*, uint, IntPtr, void> _vkUpdateDescriptorSets;
    private delegate* unmanaged<IntPtr, VkFramebufferCreateInfo*, IntPtr, out ulong, int> _vkCreateFramebuffer;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyFramebuffer;
    private delegate* unmanaged<IntPtr, VkCommandPoolCreateInfo*, IntPtr, out ulong, int> _vkCreateCommandPool;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyCommandPool;
    private delegate* unmanaged<IntPtr, VkCommandBufferAllocateInfo*, IntPtr*, int> _vkAllocateCommandBuffers;
    private delegate* unmanaged<IntPtr, uint, int> _vkResetCommandBuffer;
    private delegate* unmanaged<IntPtr, VkCommandBufferBeginInfo*, int> _vkBeginCommandBuffer;
    private delegate* unmanaged<IntPtr, int> _vkEndCommandBuffer;
    private delegate* unmanaged<IntPtr, VkRenderPassBeginInfo*, int, void> _vkCmdBeginRenderPass;
    private delegate* unmanaged<IntPtr, void> _vkCmdEndRenderPass;
    private delegate* unmanaged<IntPtr, int, ulong, void> _vkCmdBindPipeline;
    private delegate* unmanaged<IntPtr, int, ulong, uint, uint, ulong*, uint, uint*, void> _vkCmdBindDescriptorSets;
    private delegate* unmanaged<IntPtr, uint, uint, VkViewport*, void> _vkCmdSetViewport;
    private delegate* unmanaged<IntPtr, uint, uint, VkRect2D*, void> _vkCmdSetScissor;
    private delegate* unmanaged<IntPtr, ulong, uint, uint, uint, void*, void> _vkCmdPushConstants;
    private delegate* unmanaged<IntPtr, uint, uint, ulong*, ulong*, void> _vkCmdBindVertexBuffers;
    private delegate* unmanaged<IntPtr, ulong, ulong, int, void> _vkCmdBindIndexBuffer;
    private delegate* unmanaged<IntPtr, uint, uint, uint, int, uint, void> _vkCmdDrawIndexed;
    private delegate* unmanaged<IntPtr, uint, uint, uint, uint, void> _vkCmdDraw;
    private delegate* unmanaged<IntPtr, VkFenceCreateInfo*, IntPtr, out ulong, int> _vkCreateFence;
    private delegate* unmanaged<IntPtr, ulong, IntPtr, void> _vkDestroyFence;
    private delegate* unmanaged<IntPtr, uint, ulong*, uint, ulong, int> _vkWaitForFences;
    private delegate* unmanaged<IntPtr, uint, ulong*, int> _vkResetFences;
    private delegate* unmanaged<IntPtr, uint, VkSubmitInfo*, ulong, int> _vkQueueSubmit;

    [StructLayout(LayoutKind.Sequential)] private struct VkExtent2D { public uint width, height; }
    [StructLayout(LayoutKind.Sequential)] private struct VkExtent3D { public uint width, height, depth; }
    [StructLayout(LayoutKind.Sequential)] private struct VkOffset2D { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] private struct VkRect2D { public VkOffset2D offset; public VkExtent2D extent; }
    [StructLayout(LayoutKind.Sequential)] private struct VkViewport { public float x, y, width, height, minDepth, maxDepth; }
    [StructLayout(LayoutKind.Sequential)] private struct VkMemoryType { public uint propertyFlags, heapIndex; }
    [StructLayout(LayoutKind.Sequential)] private struct VkMemoryHeap { public ulong size; public uint flags, pad; }
    [StructLayout(LayoutKind.Sequential)]
    private struct VkPhysicalDeviceMemoryProperties
    {
        public uint memoryTypeCount;
        public VkMemoryType mt0, mt1, mt2, mt3, mt4, mt5, mt6, mt7, mt8, mt9, mt10, mt11, mt12, mt13, mt14, mt15,
            mt16, mt17, mt18, mt19, mt20, mt21, mt22, mt23, mt24, mt25, mt26, mt27, mt28, mt29, mt30, mt31;
        public uint memoryHeapCount;
        public VkMemoryHeap mh0, mh1, mh2, mh3, mh4, mh5, mh6, mh7, mh8, mh9, mh10, mh11, mh12, mh13, mh14, mh15;
    }
    [StructLayout(LayoutKind.Sequential)] private struct VkMemoryRequirements { public ulong size, alignment; public uint memoryTypeBits, pad; }
    [StructLayout(LayoutKind.Sequential)] private struct VkMemoryAllocateInfo { public int sType, pad; public IntPtr pNext; public ulong allocationSize; public uint memoryTypeIndex, pad2; }
    [StructLayout(LayoutKind.Sequential)] private struct VkBufferCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, pad2; public ulong size; public uint usage; public int sharingMode; public uint queueFamilyIndexCount, pad3; public IntPtr pQueueFamilyIndices; }
    [StructLayout(LayoutKind.Sequential)] private struct VkImageCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags; public int imageType, format; public VkExtent3D extent; public uint mipLevels, arrayLayers; public int samples, tiling; public uint usage; public int sharingMode; public uint queueFamilyIndexCount, pad3; public IntPtr pQueueFamilyIndices; public int initialLayout, pad4; }
    [StructLayout(LayoutKind.Sequential)] private struct VkImageSubresourceRange { public uint aspectMask, baseMipLevel, levelCount, baseArrayLayer, layerCount; }
    [StructLayout(LayoutKind.Sequential)] private struct VkImageViewCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, pad2; public ulong image; public int viewType, format; public uint r, g, b, a; public VkImageSubresourceRange subresourceRange; public uint pad3; }
    [StructLayout(LayoutKind.Sequential)] private struct VkSamplerCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags; public int magFilter, minFilter, mipmapMode, addressModeU, addressModeV, addressModeW; public float mipLodBias; public uint anisotropyEnable; public float maxAnisotropy; public uint compareEnable; public int compareOp; public float minLod, maxLod; public int borderColor; public uint unnormalizedCoordinates; }
    [StructLayout(LayoutKind.Sequential)] private struct VkShaderModuleCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, pad2; public nuint codeSize; public IntPtr pCode; }
    [StructLayout(LayoutKind.Sequential)] private struct VkDescriptorSetLayoutBinding { public uint binding; public int descriptorType; public uint descriptorCount, stageFlags; public IntPtr pImmutableSamplers; }
    [StructLayout(LayoutKind.Sequential)] private struct VkDescriptorSetLayoutCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, bindingCount; public VkDescriptorSetLayoutBinding* pBindings; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPushConstantRange { public uint stageFlags, offset, size; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineLayoutCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, setLayoutCount; public ulong* pSetLayouts; public uint pushConstantRangeCount, pad2; public VkPushConstantRange* pPushConstantRanges; }
    [StructLayout(LayoutKind.Sequential)] private struct VkDescriptorPoolSize { public int type; public uint descriptorCount; }
    [StructLayout(LayoutKind.Sequential)] private struct VkDescriptorPoolCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, maxSets; public uint poolSizeCount, pad2; public VkDescriptorPoolSize* pPoolSizes; }
    [StructLayout(LayoutKind.Sequential)] private struct VkDescriptorSetAllocateInfo { public int sType, pad; public IntPtr pNext; public ulong descriptorPool; public uint descriptorSetCount, pad2; public ulong* pSetLayouts; }
    [StructLayout(LayoutKind.Sequential)] private struct VkDescriptorBufferInfo { public ulong buffer, offset, range; }
    [StructLayout(LayoutKind.Sequential)] private struct VkDescriptorImageInfo { public ulong sampler, imageView; public int imageLayout, pad; }
    [StructLayout(LayoutKind.Sequential)] private struct VkWriteDescriptorSet { public int sType, pad; public IntPtr pNext; public ulong dstSet; public uint dstBinding, dstArrayElement, descriptorCount; public int descriptorType; public VkDescriptorImageInfo* pImageInfo; public VkDescriptorBufferInfo* pBufferInfo; public IntPtr pTexelBufferView; }
    [StructLayout(LayoutKind.Sequential)] private struct VkAttachmentDescription { public uint flags; public int format, samples, loadOp, storeOp, stencilLoadOp, stencilStoreOp, initialLayout, finalLayout; }
    [StructLayout(LayoutKind.Sequential)] private struct VkAttachmentReference { public uint attachment; public int layout; }
    [StructLayout(LayoutKind.Sequential)] private struct VkSubpassDescription { public uint flags; public int pipelineBindPoint; public uint inputAttachmentCount, pad; public IntPtr pInputAttachments; public uint colorAttachmentCount, pad2; public VkAttachmentReference* pColorAttachments; public IntPtr pResolveAttachments; public VkAttachmentReference* pDepthStencilAttachment; public uint preserveAttachmentCount, pad3; public IntPtr pPreserveAttachments; }
    [StructLayout(LayoutKind.Sequential)] private struct VkSubpassDependency { public uint srcSubpass, dstSubpass, srcStageMask, dstStageMask, srcAccessMask, dstAccessMask, dependencyFlags; }
    [StructLayout(LayoutKind.Sequential)] private struct VkRenderPassCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, attachmentCount; public VkAttachmentDescription* pAttachments; public uint subpassCount, pad2; public VkSubpassDescription* pSubpasses; public uint dependencyCount, pad3; public VkSubpassDependency* pDependencies; }
    [StructLayout(LayoutKind.Sequential)] private struct VkFramebufferCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, pad2; public ulong renderPass; public uint attachmentCount, pad3; public ulong* pAttachments; public uint width, height, layers, pad4; }
    [StructLayout(LayoutKind.Sequential)] private struct VkCommandPoolCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, queueFamilyIndex; }
    [StructLayout(LayoutKind.Sequential)] private struct VkCommandBufferAllocateInfo { public int sType, pad; public IntPtr pNext; public ulong commandPool; public int level; public uint commandBufferCount; }
    [StructLayout(LayoutKind.Sequential)] private struct VkCommandBufferBeginInfo { public int sType, pad; public IntPtr pNext; public uint flags, pad2; public IntPtr pInheritanceInfo; }
    [StructLayout(LayoutKind.Explicit, Size = 16)] private struct VkClearValue { [FieldOffset(0)] public float r; [FieldOffset(4)] public float g; [FieldOffset(8)] public float b; [FieldOffset(12)] public float a; [FieldOffset(0)] public float depth; [FieldOffset(4)] public uint stencil; }
    [StructLayout(LayoutKind.Sequential)] private struct VkRenderPassBeginInfo { public int sType, pad; public IntPtr pNext; public ulong renderPass, framebuffer; public VkRect2D renderArea; public uint clearValueCount, pad2; public VkClearValue* pClearValues; }
    [StructLayout(LayoutKind.Sequential)] private struct VkFenceCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, pad2; }
    [StructLayout(LayoutKind.Sequential)] private struct VkSubmitInfo { public int sType, pad; public IntPtr pNext; public uint waitSemaphoreCount, pad2; public ulong* pWaitSemaphores; public uint* pWaitDstStageMask; public uint commandBufferCount, pad3; public IntPtr* pCommandBuffers; public uint signalSemaphoreCount, pad4; public ulong* pSignalSemaphores; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineShaderStageCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, stage; public ulong module; public byte* pName; public IntPtr pSpecializationInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct VkVertexInputBindingDescription { public uint binding, stride; public int inputRate; }
    [StructLayout(LayoutKind.Sequential)] private struct VkVertexInputAttributeDescription { public uint location, binding; public int format; public uint offset; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineVertexInputStateCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, vertexBindingDescriptionCount; public VkVertexInputBindingDescription* pVertexBindingDescriptions; public uint vertexAttributeDescriptionCount, pad2; public VkVertexInputAttributeDescription* pVertexAttributeDescriptions; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineInputAssemblyStateCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags; public int topology; public uint primitiveRestartEnable, pad2; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineViewportStateCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, viewportCount; public IntPtr pViewports; public uint scissorCount, pad2; public IntPtr pScissors; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineRasterizationStateCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, depthClampEnable, rasterizerDiscardEnable; public int polygonMode; public uint cullMode; public int frontFace; public uint depthBiasEnable; public float depthBiasConstantFactor, depthBiasClamp, depthBiasSlopeFactor, lineWidth; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineMultisampleStateCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags; public int rasterizationSamples; public uint sampleShadingEnable; public float minSampleShading; public IntPtr pSampleMask; public uint alphaToCoverageEnable, alphaToOneEnable; }
    [StructLayout(LayoutKind.Sequential)] private struct VkStencilOpState { public int failOp, passOp, depthFailOp, compareOp; public uint compareMask, writeMask, reference; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineDepthStencilStateCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, depthTestEnable, depthWriteEnable; public int depthCompareOp; public uint depthBoundsTestEnable, stencilTestEnable; public VkStencilOpState front, back; public float minDepthBounds, maxDepthBounds; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineColorBlendAttachmentState { public uint blendEnable; public int srcColorBlendFactor, dstColorBlendFactor, colorBlendOp, srcAlphaBlendFactor, dstAlphaBlendFactor, alphaBlendOp; public uint colorWriteMask; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineColorBlendStateCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, logicOpEnable; public int logicOp; public uint attachmentCount; public VkPipelineColorBlendAttachmentState* pAttachments; public float b0, b1, b2, b3; }
    [StructLayout(LayoutKind.Sequential)] private struct VkPipelineDynamicStateCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, dynamicStateCount; public int* pDynamicStates; }
    [StructLayout(LayoutKind.Sequential)] private struct VkGraphicsPipelineCreateInfo { public int sType, pad; public IntPtr pNext; public uint flags, stageCount; public VkPipelineShaderStageCreateInfo* pStages; public VkPipelineVertexInputStateCreateInfo* pVertexInputState; public VkPipelineInputAssemblyStateCreateInfo* pInputAssemblyState; public IntPtr pTessellationState; public VkPipelineViewportStateCreateInfo* pViewportState; public VkPipelineRasterizationStateCreateInfo* pRasterizationState; public VkPipelineMultisampleStateCreateInfo* pMultisampleState; public VkPipelineDepthStencilStateCreateInfo* pDepthStencilState; public VkPipelineColorBlendStateCreateInfo* pColorBlendState; public VkPipelineDynamicStateCreateInfo* pDynamicState; public ulong layout, renderPass; public uint subpass, pad2; public ulong basePipelineHandle; public int basePipelineIndex, pad3; }

    private void InitializeVulkan()
    {
        _vkDevice = _swapchain.NativeDevice;
        _vkPhysDevice = _swapchain.NativePhysicalDevice;
        _vkQueue = _swapchain.NativeQueue;
        if (!NativeLibrary.TryLoad(OperatingSystem.IsWindows() ? "vulkan-1.dll" : "libvulkan.so.1", out _vkLib))
            throw new PlatformNotSupportedException("Vulkan loader is unavailable.");
        if (!NativeLibrary.TryGetExport(_vkLib, "vkGetDeviceProcAddr", out IntPtr gdpa) ||
            !NativeLibrary.TryGetExport(_vkLib, "vkGetPhysicalDeviceMemoryProperties", out IntPtr gpmp))
            throw new PlatformNotSupportedException("Vulkan loader missing core exports.");
        _vkGetDeviceProcAddr = (delegate* unmanaged<IntPtr, byte*, IntPtr>)gdpa;
        _vkGetPhysicalDeviceMemoryProperties = (delegate* unmanaged<IntPtr, VkPhysicalDeviceMemoryProperties*, void>)gpmp;

        _vkDeviceWaitIdle = (delegate* unmanaged<IntPtr, int>)GetVkProc("vkDeviceWaitIdle");
        _vkCreateBuffer = (delegate* unmanaged<IntPtr, VkBufferCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateBuffer");
        _vkDestroyBuffer = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyBuffer");
        _vkGetBufferMemoryRequirements = (delegate* unmanaged<IntPtr, ulong, out VkMemoryRequirements, void>)GetVkProc("vkGetBufferMemoryRequirements");
        _vkAllocateMemory = (delegate* unmanaged<IntPtr, VkMemoryAllocateInfo*, IntPtr, out ulong, int>)GetVkProc("vkAllocateMemory");
        _vkFreeMemory = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkFreeMemory");
        _vkBindBufferMemory = (delegate* unmanaged<IntPtr, ulong, ulong, ulong, int>)GetVkProc("vkBindBufferMemory");
        _vkMapMemory = (delegate* unmanaged<IntPtr, ulong, ulong, ulong, uint, out void*, int>)GetVkProc("vkMapMemory");
        _vkUnmapMemory = (delegate* unmanaged<IntPtr, ulong, void>)GetVkProc("vkUnmapMemory");
        _vkCreateImage = (delegate* unmanaged<IntPtr, VkImageCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateImage");
        _vkDestroyImage = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyImage");
        _vkGetImageMemoryRequirements = (delegate* unmanaged<IntPtr, ulong, out VkMemoryRequirements, void>)GetVkProc("vkGetImageMemoryRequirements");
        _vkBindImageMemory = (delegate* unmanaged<IntPtr, ulong, ulong, ulong, int>)GetVkProc("vkBindImageMemory");
        _vkCreateImageView = (delegate* unmanaged<IntPtr, VkImageViewCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateImageView");
        _vkDestroyImageView = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyImageView");
        _vkCreateSampler = (delegate* unmanaged<IntPtr, VkSamplerCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateSampler");
        _vkDestroySampler = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroySampler");
        _vkCreateShaderModule = (delegate* unmanaged<IntPtr, VkShaderModuleCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateShaderModule");
        _vkDestroyShaderModule = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyShaderModule");
        _vkCreateDescriptorSetLayout = (delegate* unmanaged<IntPtr, VkDescriptorSetLayoutCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateDescriptorSetLayout");
        _vkDestroyDescriptorSetLayout = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyDescriptorSetLayout");
        _vkCreatePipelineLayout = (delegate* unmanaged<IntPtr, VkPipelineLayoutCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreatePipelineLayout");
        _vkDestroyPipelineLayout = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyPipelineLayout");
        _vkCreateRenderPass = (delegate* unmanaged<IntPtr, VkRenderPassCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateRenderPass");
        _vkDestroyRenderPass = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyRenderPass");
        _vkCreateGraphicsPipelines = (delegate* unmanaged<IntPtr, ulong, uint, VkGraphicsPipelineCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateGraphicsPipelines");
        _vkDestroyPipeline = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyPipeline");
        _vkCreateDescriptorPool = (delegate* unmanaged<IntPtr, VkDescriptorPoolCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateDescriptorPool");
        _vkDestroyDescriptorPool = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyDescriptorPool");
        _vkAllocateDescriptorSets = (delegate* unmanaged<IntPtr, VkDescriptorSetAllocateInfo*, ulong*, int>)GetVkProc("vkAllocateDescriptorSets");
        _vkUpdateDescriptorSets = (delegate* unmanaged<IntPtr, uint, VkWriteDescriptorSet*, uint, IntPtr, void>)GetVkProc("vkUpdateDescriptorSets");
        _vkCreateFramebuffer = (delegate* unmanaged<IntPtr, VkFramebufferCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateFramebuffer");
        _vkDestroyFramebuffer = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyFramebuffer");
        _vkCreateCommandPool = (delegate* unmanaged<IntPtr, VkCommandPoolCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateCommandPool");
        _vkDestroyCommandPool = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyCommandPool");
        _vkAllocateCommandBuffers = (delegate* unmanaged<IntPtr, VkCommandBufferAllocateInfo*, IntPtr*, int>)GetVkProc("vkAllocateCommandBuffers");
        _vkResetCommandBuffer = (delegate* unmanaged<IntPtr, uint, int>)GetVkProc("vkResetCommandBuffer");
        _vkBeginCommandBuffer = (delegate* unmanaged<IntPtr, VkCommandBufferBeginInfo*, int>)GetVkProc("vkBeginCommandBuffer");
        _vkEndCommandBuffer = (delegate* unmanaged<IntPtr, int>)GetVkProc("vkEndCommandBuffer");
        _vkCmdBeginRenderPass = (delegate* unmanaged<IntPtr, VkRenderPassBeginInfo*, int, void>)GetVkProc("vkCmdBeginRenderPass");
        _vkCmdEndRenderPass = (delegate* unmanaged<IntPtr, void>)GetVkProc("vkCmdEndRenderPass");
        _vkCmdBindPipeline = (delegate* unmanaged<IntPtr, int, ulong, void>)GetVkProc("vkCmdBindPipeline");
        _vkCmdBindDescriptorSets = (delegate* unmanaged<IntPtr, int, ulong, uint, uint, ulong*, uint, uint*, void>)GetVkProc("vkCmdBindDescriptorSets");
        _vkCmdSetViewport = (delegate* unmanaged<IntPtr, uint, uint, VkViewport*, void>)GetVkProc("vkCmdSetViewport");
        _vkCmdSetScissor = (delegate* unmanaged<IntPtr, uint, uint, VkRect2D*, void>)GetVkProc("vkCmdSetScissor");
        _vkCmdPushConstants = (delegate* unmanaged<IntPtr, ulong, uint, uint, uint, void*, void>)GetVkProc("vkCmdPushConstants");
        _vkCmdBindVertexBuffers = (delegate* unmanaged<IntPtr, uint, uint, ulong*, ulong*, void>)GetVkProc("vkCmdBindVertexBuffers");
        _vkCmdBindIndexBuffer = (delegate* unmanaged<IntPtr, ulong, ulong, int, void>)GetVkProc("vkCmdBindIndexBuffer");
        _vkCmdDrawIndexed = (delegate* unmanaged<IntPtr, uint, uint, uint, int, uint, void>)GetVkProc("vkCmdDrawIndexed");
        _vkCmdDraw = (delegate* unmanaged<IntPtr, uint, uint, uint, uint, void>)GetVkProc("vkCmdDraw");
        _vkCreateFence = (delegate* unmanaged<IntPtr, VkFenceCreateInfo*, IntPtr, out ulong, int>)GetVkProc("vkCreateFence");
        _vkDestroyFence = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)GetVkProc("vkDestroyFence");
        _vkWaitForFences = (delegate* unmanaged<IntPtr, uint, ulong*, uint, ulong, int>)GetVkProc("vkWaitForFences");
        _vkResetFences = (delegate* unmanaged<IntPtr, uint, ulong*, int>)GetVkProc("vkResetFences");
        _vkQueueSubmit = (delegate* unmanaged<IntPtr, uint, VkSubmitInfo*, ulong, int>)GetVkProc("vkQueueSubmit");

        _vkCachedFormat = _swapchain.PixelFormat switch { SwapchainPixelFormat.Bgra8Unorm => 44, SwapchainPixelFormat.Rgba16Float => 97, _ => 37 };

        // Descriptor set layouts:
        //   City+Shadow: 0=SSBO (VS), 1=UBO ShadowLightCB (FS), 2=SAMPLED_IMAGE ShadowMap (FS), 3=SAMPLER (FS)
        //   VFX:         0=SSBO (VS)
        //   Post heat:   0=SceneColor, 1=HeatMask, 2=Sampler
        VkDescriptorSetLayoutBinding* cityBinds = stackalloc VkDescriptorSetLayoutBinding[4];
        cityBinds[0] = new VkDescriptorSetLayoutBinding { binding = 0, descriptorType = 7 /* SSBO */, descriptorCount = 1, stageFlags = 1 /* VS */ };
        cityBinds[1] = new VkDescriptorSetLayoutBinding { binding = 1, descriptorType = 6 /* UBO */, descriptorCount = 1, stageFlags = 16 /* FS */ };
        cityBinds[2] = new VkDescriptorSetLayoutBinding { binding = 2, descriptorType = 2 /* SAMPLED_IMAGE */, descriptorCount = 1, stageFlags = 16 /* FS */ };
        cityBinds[3] = new VkDescriptorSetLayoutBinding { binding = 3, descriptorType = 0 /* SAMPLER */, descriptorCount = 1, stageFlags = 16 /* FS */ };
        var dslCi = new VkDescriptorSetLayoutCreateInfo { sType = 32, bindingCount = 4, pBindings = cityBinds };
        CheckVk(_vkCreateDescriptorSetLayout(_vkDevice, &dslCi, IntPtr.Zero, out _vkDescSetLayout), "CreateCityDsl");

        var vfxBind = new VkDescriptorSetLayoutBinding { binding = 0, descriptorType = 7 /* SSBO */, descriptorCount = 1, stageFlags = 1 /* VS */ };
        var vfxDslCi = new VkDescriptorSetLayoutCreateInfo { sType = 32, bindingCount = 1, pBindings = &vfxBind };
        CheckVk(_vkCreateDescriptorSetLayout(_vkDevice, &vfxDslCi, IntPtr.Zero, out _vkVfxDescSetLayout), "CreateVfxDsl");

        VkDescriptorSetLayoutBinding* postBinds = stackalloc VkDescriptorSetLayoutBinding[3];
        postBinds[0] = new VkDescriptorSetLayoutBinding { binding = 0, descriptorType = 2 /* SAMPLED_IMAGE */, descriptorCount = 1, stageFlags = 16 /* FS */ };
        postBinds[1] = new VkDescriptorSetLayoutBinding { binding = 1, descriptorType = 2 /* SAMPLED_IMAGE */, descriptorCount = 1, stageFlags = 16 };
        postBinds[2] = new VkDescriptorSetLayoutBinding { binding = 2, descriptorType = 0 /* SAMPLER */, descriptorCount = 1, stageFlags = 16 };
        var postDslCi = new VkDescriptorSetLayoutCreateInfo { sType = 32, bindingCount = 3, pBindings = postBinds };
        CheckVk(_vkCreateDescriptorSetLayout(_vkDevice, &postDslCi, IntPtr.Zero, out _vkPostDescSetLayout), "CreatePostDsl");

        VkDescriptorPoolSize* poolSizes = stackalloc VkDescriptorPoolSize[4];
        poolSizes[0] = new VkDescriptorPoolSize { type = 7, descriptorCount = VkFramesInFlight * 2 };
        poolSizes[1] = new VkDescriptorPoolSize { type = 6, descriptorCount = VkFramesInFlight };
        poolSizes[2] = new VkDescriptorPoolSize { type = 2, descriptorCount = 2 + VkFramesInFlight };
        poolSizes[3] = new VkDescriptorPoolSize { type = 0, descriptorCount = 1 + VkFramesInFlight };
        var dpCi = new VkDescriptorPoolCreateInfo { sType = 33, maxSets = VkFramesInFlight * 2 + 1, poolSizeCount = 4, pPoolSizes = poolSizes };
        CheckVk(_vkCreateDescriptorPool(_vkDevice, &dpCi, IntPtr.Zero, out _vkDescPool), "CreateDescPool");

        var sampCi = new VkSamplerCreateInfo { sType = 31, magFilter = 1, minFilter = 1, mipmapMode = 1, addressModeU = 2 /* CLAMP */, addressModeV = 2, addressModeW = 2, maxLod = 1f };
        CheckVk(_vkCreateSampler(_vkDevice, &sampCi, IntPtr.Zero, out _vkSampler), "CreateSampler");

        // Pipeline layouts
        ulong cityL = _vkDescSetLayout;
        var cityPush = new VkPushConstantRange { stageFlags = 1 | 16, size = (uint)sizeof(CityDrawPushConstants) };
        var plCi = new VkPipelineLayoutCreateInfo { sType = 30, setLayoutCount = 1, pSetLayouts = &cityL, pushConstantRangeCount = 1, pPushConstantRanges = &cityPush };
        CheckVk(_vkCreatePipelineLayout(_vkDevice, &plCi, IntPtr.Zero, out _vkPipelineLayout), "CreateCityPl");

        ulong vfxL = _vkVfxDescSetLayout;
        var vfxPlCi = new VkPipelineLayoutCreateInfo { sType = 30, setLayoutCount = 1, pSetLayouts = &vfxL, pushConstantRangeCount = 1, pPushConstantRanges = &cityPush };
        CheckVk(_vkCreatePipelineLayout(_vkDevice, &vfxPlCi, IntPtr.Zero, out _vkVfxPipelineLayout), "CreateVfxPl");

        ulong postL = _vkPostDescSetLayout;
        var postPush = new VkPushConstantRange { stageFlags = 16, size = (uint)sizeof(PostHeatPushConstants) };
        var postPlCi = new VkPipelineLayoutCreateInfo { sType = 30, setLayoutCount = 1, pSetLayouts = &postL, pushConstantRangeCount = 1, pPushConstantRanges = &postPush };
        CheckVk(_vkCreatePipelineLayout(_vkDevice, &postPlCi, IntPtr.Zero, out _vkPostPipelineLayout), "CreatePostPl");

        // Persistent 2048x2048 shadow map image.
        CreateVulkanImage2D(ShadowMapSize, ShadowMapSize, VK_FORMAT_D32_SFLOAT, 0x20 | 0x4 /* DEPTH | SAMPLED */, 2 /* DEPTH */, out _vkShadowImage, out _vkShadowMem, out _vkShadowView);

        CreateVulkanRenderPassesAndPipelines();

        ulong shView = _vkShadowView;
        var fbShCi = new VkFramebufferCreateInfo { sType = 37, renderPass = _vkRenderPassShadow, attachmentCount = 1, pAttachments = &shView, width = ShadowMapSize, height = ShadowMapSize, layers = 1 };
        CheckVk(_vkCreateFramebuffer(_vkDevice, &fbShCi, IntPtr.Zero, out _vkFbShadow), "CreateFbShadow");

        var dsAiPost = new VkDescriptorSetAllocateInfo { sType = 34, descriptorPool = _vkDescPool, descriptorSetCount = 1, pSetLayouts = &postL };
        fixed (ulong* pDs = &_vkPostDescSet) CheckVk(_vkAllocateDescriptorSets(_vkDevice, &dsAiPost, pDs), "AllocPostDs");

        RecreateVulkanOffscreenTargets();

        var cpCi = new VkCommandPoolCreateInfo { sType = 39, flags = 2, queueFamilyIndex = 0 };
        CheckVk(_vkCreateCommandPool(_vkDevice, &cpCi, IntPtr.Zero, out _vkCmdPool), "CreateCmdPool");

        _vkCmdBuffers = new IntPtr[VkFramesInFlight];
        _vkFences = new ulong[VkFramesInFlight];
        _vkDescSets = new ulong[VkFramesInFlight];
        _vkVfxDescSets = new ulong[VkFramesInFlight];
        _vkInstanceBuffers = new ulong[VkFramesInFlight];
        _vkInstanceMemories = new ulong[VkFramesInFlight];
        _vkInstanceMapped = new IntPtr[VkFramesInFlight];
        _vkShadowUboBuffers = new ulong[VkFramesInFlight];
        _vkShadowUboMemories = new ulong[VkFramesInFlight];
        _vkShadowUboMapped = new IntPtr[VkFramesInFlight];
        _vkVfxBuffers = new ulong[VkFramesInFlight];
        _vkVfxMemories = new ulong[VkFramesInFlight];
        _vkVfxMapped = new IntPtr[VkFramesInFlight];

        fixed (IntPtr* pCmds = _vkCmdBuffers)
        {
            var cbAi = new VkCommandBufferAllocateInfo { sType = 40, commandPool = _vkCmdPool, commandBufferCount = VkFramesInFlight };
            CheckVk(_vkAllocateCommandBuffers(_vkDevice, &cbAi, pCmds), "AllocCmdBufs");
        }

        ulong instBytes = (ulong)sizeof(MeshInstance3D) * (ulong)_maxInstances;
        ulong vfxBytes = (ulong)sizeof(VfxParticle3D) * (ulong)(_maxVfxParticles * 2);
        VkWriteDescriptorSet* writes = stackalloc VkWriteDescriptorSet[5];
        for (int i = 0; i < VkFramesInFlight; i++)
        {
            var fCi = new VkFenceCreateInfo { sType = 8, flags = 1 };
            CheckVk(_vkCreateFence(_vkDevice, &fCi, IntPtr.Zero, out _vkFences[i]), "CreateFence");

            CreateVulkanBuffer(instBytes, 0x20, 0x2 | 0x4, out _vkInstanceBuffers[i], out _vkInstanceMemories[i]);
            void* m; CheckVk(_vkMapMemory(_vkDevice, _vkInstanceMemories[i], 0, instBytes, 0, out m), "MapInst");
            _vkInstanceMapped[i] = (IntPtr)m;

            CreateVulkanBuffer(256, 0x10 /* UNIFORM_BUFFER */, 0x2 | 0x4, out _vkShadowUboBuffers[i], out _vkShadowUboMemories[i]);
            CheckVk(_vkMapMemory(_vkDevice, _vkShadowUboMemories[i], 0, 256, 0, out m), "MapShadowUbo");
            _vkShadowUboMapped[i] = (IntPtr)m;

            CreateVulkanBuffer(vfxBytes, 0x20, 0x2 | 0x4, out _vkVfxBuffers[i], out _vkVfxMemories[i]);
            CheckVk(_vkMapMemory(_vkDevice, _vkVfxMemories[i], 0, vfxBytes, 0, out m), "MapVfx");
            _vkVfxMapped[i] = (IntPtr)m;

            ulong dsC = 0, dsV = 0;
            var aiC = new VkDescriptorSetAllocateInfo { sType = 34, descriptorPool = _vkDescPool, descriptorSetCount = 1, pSetLayouts = &cityL };
            var aiV = new VkDescriptorSetAllocateInfo { sType = 34, descriptorPool = _vkDescPool, descriptorSetCount = 1, pSetLayouts = &vfxL };
            CheckVk(_vkAllocateDescriptorSets(_vkDevice, &aiC, &dsC), "AllocCityDs");
            CheckVk(_vkAllocateDescriptorSets(_vkDevice, &aiV, &dsV), "AllocVfxDs");
            _vkDescSets[i] = dsC; _vkVfxDescSets[i] = dsV;

            var biC = new VkDescriptorBufferInfo { buffer = _vkInstanceBuffers[i], range = instBytes };
            var biSh = new VkDescriptorBufferInfo { buffer = _vkShadowUboBuffers[i], range = 256 };
            var iiSh = new VkDescriptorImageInfo { imageView = _vkShadowView, imageLayout = 5 };
            var iiSp = new VkDescriptorImageInfo { sampler = _vkSampler };
            var biV = new VkDescriptorBufferInfo { buffer = _vkVfxBuffers[i], range = vfxBytes };
            writes[0] = new VkWriteDescriptorSet { sType = 35, dstSet = dsC, dstBinding = 0, descriptorCount = 1, descriptorType = 7, pBufferInfo = &biC };
            writes[1] = new VkWriteDescriptorSet { sType = 35, dstSet = dsC, dstBinding = 1, descriptorCount = 1, descriptorType = 6, pBufferInfo = &biSh };
            writes[2] = new VkWriteDescriptorSet { sType = 35, dstSet = dsC, dstBinding = 2, descriptorCount = 1, descriptorType = 2, pImageInfo = &iiSh };
            writes[3] = new VkWriteDescriptorSet { sType = 35, dstSet = dsC, dstBinding = 3, descriptorCount = 1, descriptorType = 0, pImageInfo = &iiSp };
            writes[4] = new VkWriteDescriptorSet { sType = 35, dstSet = dsV, dstBinding = 0, descriptorCount = 1, descriptorType = 7, pBufferInfo = &biV };
            _vkUpdateDescriptorSets(_vkDevice, 5, writes, 0, IntPtr.Zero);
        }
    }

    private void CreateVulkanRenderPassesAndPipelines()
    {
        // Pass 0: 2048x2048 Directional Shadow Map (depth-only -> SHADER_READ_ONLY_OPTIMAL).
        var shAtt = new VkAttachmentDescription { format = VK_FORMAT_D32_SFLOAT, samples = 1, loadOp = 1, storeOp = 0 /* STORE */, stencilLoadOp = 2, stencilStoreOp = 1, initialLayout = 0, finalLayout = 5 /* SHADER_READ_ONLY */ };
        var shRef = new VkAttachmentReference { attachment = 0, layout = 3 /* DEPTH_STENCIL_ATTACHMENT */ };
        var subSh = new VkSubpassDescription { pDepthStencilAttachment = &shRef };
        VkSubpassDependency* depSh = stackalloc VkSubpassDependency[2];
        depSh[0] = new VkSubpassDependency { srcSubpass = uint.MaxValue, dstSubpass = 0, srcStageMask = 0x80 /* FS */, dstStageMask = 0x100 /* EARLY_FRAG */, srcAccessMask = 0x20 /* SHADER_READ */, dstAccessMask = 0x400 /* DS_WRITE */ };
        depSh[1] = new VkSubpassDependency { srcSubpass = 0, dstSubpass = uint.MaxValue, srcStageMask = 0x200 /* LATE_FRAG */, dstStageMask = 0x80 /* FS */, srcAccessMask = 0x400, dstAccessMask = 0x20 };
        var rpShCi = new VkRenderPassCreateInfo { sType = 38, attachmentCount = 1, pAttachments = &shAtt, subpassCount = 1, pSubpasses = &subSh, dependencyCount = 2, pDependencies = depSh };
        CheckVk(_vkCreateRenderPass(_vkDevice, &rpShCi, IntPtr.Zero, out _vkRenderPassShadow), "CreateRpShadow");

        // Pass 1+2a: SceneColor (RGBA8 -> SHADER_READ_ONLY_OPTIMAL) + D32_SFLOAT depth (store depth for Pass 2b!).
        VkAttachmentDescription* sAtts = stackalloc VkAttachmentDescription[2];
        sAtts[0] = new VkAttachmentDescription { format = VK_FORMAT_R8G8B8A8_UNORM, samples = 1, loadOp = 1, storeOp = 0, stencilLoadOp = 2, stencilStoreOp = 1, initialLayout = 0, finalLayout = 5 /* SHADER_READ_ONLY */ };
        sAtts[1] = new VkAttachmentDescription { format = VK_FORMAT_D32_SFLOAT, samples = 1, loadOp = 1, storeOp = 0 /* STORE */, stencilLoadOp = 2, stencilStoreOp = 1, initialLayout = 0, finalLayout = 3 };
        var cRef = new VkAttachmentReference { attachment = 0, layout = 2 };
        var dRef = new VkAttachmentReference { attachment = 1, layout = 3 };
        var subS = new VkSubpassDescription { colorAttachmentCount = 1, pColorAttachments = &cRef, pDepthStencilAttachment = &dRef };
        var depS = new VkSubpassDependency { srcSubpass = uint.MaxValue, dstSubpass = 0, srcStageMask = 0x400 | 0x100, dstStageMask = 0x400 | 0x100, dstAccessMask = 0x100 | 0x400 };
        var rpSceneCi = new VkRenderPassCreateInfo { sType = 38, attachmentCount = 2, pAttachments = sAtts, subpassCount = 1, pSubpasses = &subS, dependencyCount = 1, pDependencies = &depS };
        CheckVk(_vkCreateRenderPass(_vkDevice, &rpSceneCi, IntPtr.Zero, out _vkRenderPassScene), "CreateRpScene");

        // Pass 2b: HeatMask (RGBA8 -> SHADER_READ_ONLY) + existing D32_SFLOAT depth (LOAD!).
        VkAttachmentDescription* hAtts = stackalloc VkAttachmentDescription[2];
        hAtts[0] = new VkAttachmentDescription { format = VK_FORMAT_R8G8B8A8_UNORM, samples = 1, loadOp = 1, storeOp = 0, stencilLoadOp = 2, stencilStoreOp = 1, initialLayout = 0, finalLayout = 5 };
        hAtts[1] = new VkAttachmentDescription { format = VK_FORMAT_D32_SFLOAT, samples = 1, loadOp = 0 /* LOAD */, storeOp = 1, stencilLoadOp = 2, stencilStoreOp = 1, initialLayout = 3, finalLayout = 3 };
        var rpHeatCi = new VkRenderPassCreateInfo { sType = 38, attachmentCount = 2, pAttachments = hAtts, subpassCount = 1, pSubpasses = &subS, dependencyCount = 1, pDependencies = &depS };
        CheckVk(_vkCreateRenderPass(_vkDevice, &rpHeatCi, IntPtr.Zero, out _vkRenderPassHeat), "CreateRpHeat");

        // Pass 3: Post-heat composite -> Swapchain backbuffer.
        var pAtt = new VkAttachmentDescription { format = _vkCachedFormat, samples = 1, loadOp = 2 /* DONT_CARE */, storeOp = 0, stencilLoadOp = 2, stencilStoreOp = 1, initialLayout = 0, finalLayout = 1000001002 };
        var subP = new VkSubpassDescription { colorAttachmentCount = 1, pColorAttachments = &cRef };
        var depP = new VkSubpassDependency { srcSubpass = uint.MaxValue, dstSubpass = 0, srcStageMask = 0x400, dstStageMask = 0x400, dstAccessMask = 0x100 };
        var rpPostCi = new VkRenderPassCreateInfo { sType = 38, attachmentCount = 1, pAttachments = &pAtt, subpassCount = 1, pSubpasses = &subP, dependencyCount = 1, pDependencies = &depP };
        CheckVk(_vkCreateRenderPass(_vkDevice, &rpPostCi, IntPtr.Zero, out _vkRenderPassPost), "CreateRpPost");

        _vkShadowPipeline = CreateVkShadowPso("city_shadow_vs.spv", "VSMain", _vkPipelineLayout, _vkRenderPassShadow);
        _vkPipeline = CreateVkPso("city_inst_vs.spv", "city_inst_ps.spv", "VSMain", "PSMain", _vkPipelineLayout, _vkRenderPassScene, hasVertexInput: true, blendEnable: false, depthTest: true, depthWrite: true);
        _vkFlamePipeline = CreateVkPso("city_vfx_vs.spv", "city_vfx_flame_ps.spv", "VSMain", "PSFlame", _vkVfxPipelineLayout, _vkRenderPassScene, hasVertexInput: false, blendEnable: true, depthTest: true, depthWrite: false);
        _vkHeatPipeline = CreateVkPso("city_vfx_vs.spv", "city_vfx_heat_ps.spv", "VSMain", "PSHeat", _vkVfxPipelineLayout, _vkRenderPassHeat, hasVertexInput: false, blendEnable: false, depthTest: true, depthWrite: false);
        _vkPostPipeline = CreateVkPso("city_post_vs.spv", "city_post_ps.spv", "VSMain", "PSMain", _vkPostPipelineLayout, _vkRenderPassPost, hasVertexInput: false, blendEnable: false, depthTest: false, depthWrite: false);
    }

    private ulong CreateVkShadowPso(string vsName, string vsEntry, ulong layout, ulong rp)
    {
        ulong vsM = CreateShaderModule(EmbeddedShaders.LoadResource(vsName));
        byte[] vsB = Encoding.ASCII.GetBytes(vsEntry + "\0");
        try
        {
            fixed (byte* pVsN = vsB)
            {
                var st = new VkPipelineShaderStageCreateInfo { sType = 18, stage = 1, module = vsM, pName = pVsN };
                var vBind = new VkVertexInputBindingDescription { binding = 0, stride = (uint)sizeof(Vertex3D) };
                VkVertexInputAttributeDescription* vAttrs = stackalloc VkVertexInputAttributeDescription[4];
                vAttrs[0] = new VkVertexInputAttributeDescription { location = 0, format = 106, offset = 0 };
                vAttrs[1] = new VkVertexInputAttributeDescription { location = 1, format = 106, offset = 12 };
                vAttrs[2] = new VkVertexInputAttributeDescription { location = 2, format = 103, offset = 24 };
                vAttrs[3] = new VkVertexInputAttributeDescription { location = 3, format = 37, offset = 32 };
                var vi = new VkPipelineVertexInputStateCreateInfo { sType = 19, vertexBindingDescriptionCount = 1, pVertexBindingDescriptions = &vBind, vertexAttributeDescriptionCount = 4, pVertexAttributeDescriptions = vAttrs };
                var ia = new VkPipelineInputAssemblyStateCreateInfo { sType = 20, topology = 3 };
                var vp = new VkPipelineViewportStateCreateInfo { sType = 22, viewportCount = 1, scissorCount = 1 };
                var rs = new VkPipelineRasterizationStateCreateInfo { sType = 23, depthBiasEnable = 1, depthBiasConstantFactor = 1.25f, depthBiasSlopeFactor = 1.75f, lineWidth = 1f };
                var ms = new VkPipelineMultisampleStateCreateInfo { sType = 24, rasterizationSamples = 1 };
                var ds = new VkPipelineDepthStencilStateCreateInfo { sType = 25, depthTestEnable = 1, depthWriteEnable = 1, depthCompareOp = 1 };
                var cb = new VkPipelineColorBlendStateCreateInfo { sType = 26, attachmentCount = 0 };
                int* dyn = stackalloc int[2]; dyn[0] = 0; dyn[1] = 1;
                var dy = new VkPipelineDynamicStateCreateInfo { sType = 27, dynamicStateCount = 2, pDynamicStates = dyn };
                var gpi = new VkGraphicsPipelineCreateInfo { sType = 28, stageCount = 1, pStages = &st, pVertexInputState = &vi, pInputAssemblyState = &ia, pViewportState = &vp, pRasterizationState = &rs, pMultisampleState = &ms, pDepthStencilState = &ds, pColorBlendState = &cb, pDynamicState = &dy, layout = layout, renderPass = rp };
                CheckVk(_vkCreateGraphicsPipelines(_vkDevice, 0, 1, &gpi, IntPtr.Zero, out ulong pso), "CreateVkShadowPso");
                return pso;
            }
        }
        finally { _vkDestroyShaderModule(_vkDevice, vsM, IntPtr.Zero); }
    }

    private ulong CreateVkPso(string vsName, string psName, string vsEntry, string psEntry, ulong layout, ulong rp, bool hasVertexInput, bool blendEnable, bool depthTest, bool depthWrite)
    {
        ulong vsM = CreateShaderModule(EmbeddedShaders.LoadResource(vsName));
        ulong psM = CreateShaderModule(EmbeddedShaders.LoadResource(psName));
        byte[] vsB = Encoding.ASCII.GetBytes(vsEntry + "\0");
        byte[] psB = Encoding.ASCII.GetBytes(psEntry + "\0");
        try
        {
            fixed (byte* pVsN = vsB)
            fixed (byte* pPsN = psB)
            {
                VkPipelineShaderStageCreateInfo* st = stackalloc VkPipelineShaderStageCreateInfo[2];
                st[0] = new VkPipelineShaderStageCreateInfo { sType = 18, stage = 1, module = vsM, pName = pVsN };
                st[1] = new VkPipelineShaderStageCreateInfo { sType = 18, stage = 16, module = psM, pName = pPsN };

                var vBind = new VkVertexInputBindingDescription { binding = 0, stride = (uint)sizeof(Vertex3D) };
                VkVertexInputAttributeDescription* vAttrs = stackalloc VkVertexInputAttributeDescription[4];
                vAttrs[0] = new VkVertexInputAttributeDescription { location = 0, format = 106, offset = 0 };
                vAttrs[1] = new VkVertexInputAttributeDescription { location = 1, format = 106, offset = 12 };
                vAttrs[2] = new VkVertexInputAttributeDescription { location = 2, format = 103, offset = 24 };
                vAttrs[3] = new VkVertexInputAttributeDescription { location = 3, format = 37, offset = 32 };

                var vi = new VkPipelineVertexInputStateCreateInfo { sType = 19, vertexBindingDescriptionCount = hasVertexInput ? 1u : 0u, pVertexBindingDescriptions = hasVertexInput ? &vBind : null, vertexAttributeDescriptionCount = hasVertexInput ? 4u : 0u, pVertexAttributeDescriptions = hasVertexInput ? vAttrs : null };
                var ia = new VkPipelineInputAssemblyStateCreateInfo { sType = 20, topology = 3 };
                var vp = new VkPipelineViewportStateCreateInfo { sType = 22, viewportCount = 1, scissorCount = 1 };
                var rs = new VkPipelineRasterizationStateCreateInfo { sType = 23, lineWidth = 1f };
                var ms = new VkPipelineMultisampleStateCreateInfo { sType = 24, rasterizationSamples = 1 };
                var ds = new VkPipelineDepthStencilStateCreateInfo { sType = 25, depthTestEnable = depthTest ? 1u : 0u, depthWriteEnable = depthWrite ? 1u : 0u, depthCompareOp = 1 };
                var cba = new VkPipelineColorBlendAttachmentState { blendEnable = blendEnable ? 1u : 0u, srcColorBlendFactor = 6 /* SRC_ALPHA */, dstColorBlendFactor = 7 /* ONE_MINUS_SRC_ALPHA */, colorBlendOp = 0, srcAlphaBlendFactor = 1, dstAlphaBlendFactor = 7, alphaBlendOp = 0, colorWriteMask = 0xF };
                var cb = new VkPipelineColorBlendStateCreateInfo { sType = 26, attachmentCount = 1, pAttachments = &cba };
                int* dyn = stackalloc int[2]; dyn[0] = 0; dyn[1] = 1;
                var dy = new VkPipelineDynamicStateCreateInfo { sType = 27, dynamicStateCount = 2, pDynamicStates = dyn };
                var gpi = new VkGraphicsPipelineCreateInfo { sType = 28, stageCount = 2, pStages = st, pVertexInputState = &vi, pInputAssemblyState = &ia, pViewportState = &vp, pRasterizationState = &rs, pMultisampleState = &ms, pDepthStencilState = depthTest ? &ds : null, pColorBlendState = &cb, pDynamicState = &dy, layout = layout, renderPass = rp };
                CheckVk(_vkCreateGraphicsPipelines(_vkDevice, 0, 1, &gpi, IntPtr.Zero, out ulong pso), "CreateVkPso");
                return pso;
            }
        }
        finally { _vkDestroyShaderModule(_vkDevice, vsM, IntPtr.Zero); _vkDestroyShaderModule(_vkDevice, psM, IntPtr.Zero); }
    }

    private void RecreateVulkanOffscreenTargets()
    {
        if (_vkFbScene != 0) { _vkDestroyFramebuffer(_vkDevice, _vkFbScene, IntPtr.Zero); _vkFbScene = 0; }
        if (_vkFbHeat != 0) { _vkDestroyFramebuffer(_vkDevice, _vkFbHeat, IntPtr.Zero); _vkFbHeat = 0; }
        DestroyImage(ref _vkDepthImage, ref _vkDepthMem, ref _vkDepthView);
        DestroyImage(ref _vkSceneImage, ref _vkSceneMem, ref _vkSceneView);
        DestroyImage(ref _vkHeatImage, ref _vkHeatMem, ref _vkHeatView);

        uint w = (uint)Math.Max(1, _width), h = (uint)Math.Max(1, _height);
        CreateVulkanImage2D(w, h, VK_FORMAT_D32_SFLOAT, 0x20 /* DEPTH */, 2 /* DEPTH */, out _vkDepthImage, out _vkDepthMem, out _vkDepthView);
        CreateVulkanImage2D(w, h, VK_FORMAT_R8G8B8A8_UNORM, 0x10 | 0x4 /* COLOR | SAMPLED */, 1 /* COLOR */, out _vkSceneImage, out _vkSceneMem, out _vkSceneView);
        CreateVulkanImage2D(w, h, VK_FORMAT_R8G8B8A8_UNORM, 0x10 | 0x4 /* COLOR | SAMPLED */, 1 /* COLOR */, out _vkHeatImage, out _vkHeatMem, out _vkHeatView);

        ulong* sAtts = stackalloc ulong[2]; sAtts[0] = _vkSceneView; sAtts[1] = _vkDepthView;
        var fbSCi = new VkFramebufferCreateInfo { sType = 37, renderPass = _vkRenderPassScene, attachmentCount = 2, pAttachments = sAtts, width = w, height = h, layers = 1 };
        CheckVk(_vkCreateFramebuffer(_vkDevice, &fbSCi, IntPtr.Zero, out _vkFbScene), "CreateFbScene");

        ulong* hAtts = stackalloc ulong[2]; hAtts[0] = _vkHeatView; hAtts[1] = _vkDepthView;
        var fbHCi = new VkFramebufferCreateInfo { sType = 37, renderPass = _vkRenderPassHeat, attachmentCount = 2, pAttachments = hAtts, width = w, height = h, layers = 1 };
        CheckVk(_vkCreateFramebuffer(_vkDevice, &fbHCi, IntPtr.Zero, out _vkFbHeat), "CreateFbHeat");

        if (_vkPostDescSet != 0)
        {
            var ii0 = new VkDescriptorImageInfo { imageView = _vkSceneView, imageLayout = 5 };
            var ii1 = new VkDescriptorImageInfo { imageView = _vkHeatView, imageLayout = 5 };
            var iiS = new VkDescriptorImageInfo { sampler = _vkSampler };
            VkWriteDescriptorSet* writes = stackalloc VkWriteDescriptorSet[3];
            writes[0] = new VkWriteDescriptorSet { sType = 35, dstSet = _vkPostDescSet, dstBinding = 0, descriptorCount = 1, descriptorType = 2, pImageInfo = &ii0 };
            writes[1] = new VkWriteDescriptorSet { sType = 35, dstSet = _vkPostDescSet, dstBinding = 1, descriptorCount = 1, descriptorType = 2, pImageInfo = &ii1 };
            writes[2] = new VkWriteDescriptorSet { sType = 35, dstSet = _vkPostDescSet, dstBinding = 2, descriptorCount = 1, descriptorType = 0, pImageInfo = &iiS };
            _vkUpdateDescriptorSets(_vkDevice, 3, writes, 0, IntPtr.Zero);
        }
    }

    private void CreateVulkanImage2D(uint w, uint h, int format, uint usage, uint aspect, out ulong img, out ulong mem, out ulong view)
    {
        var ci = new VkImageCreateInfo { sType = 14, imageType = 1, format = format, extent = new VkExtent3D { width = w, height = h, depth = 1 }, mipLevels = 1, arrayLayers = 1, samples = 1, tiling = 0, usage = usage };
        CheckVk(_vkCreateImage(_vkDevice, &ci, IntPtr.Zero, out img), "CreateImage");
        _vkGetImageMemoryRequirements(_vkDevice, img, out VkMemoryRequirements req);
        var ai = new VkMemoryAllocateInfo { sType = 5, allocationSize = req.size, memoryTypeIndex = FindMemoryType(req.memoryTypeBits, 0x1) };
        CheckVk(_vkAllocateMemory(_vkDevice, &ai, IntPtr.Zero, out mem), "AllocImage");
        CheckVk(_vkBindImageMemory(_vkDevice, img, mem, 0), "BindImage");
        var iv = new VkImageViewCreateInfo { sType = 15, image = img, viewType = 1, format = format, subresourceRange = new VkImageSubresourceRange { aspectMask = aspect, levelCount = 1, layerCount = 1 } };
        CheckVk(_vkCreateImageView(_vkDevice, &iv, IntPtr.Zero, out view), "CreateImageView");
    }

    private void DestroyImage(ref ulong img, ref ulong mem, ref ulong view)
    {
        if (view != 0) { _vkDestroyImageView(_vkDevice, view, IntPtr.Zero); view = 0; }
        if (img != 0) { _vkDestroyImage(_vkDevice, img, IntPtr.Zero); img = 0; }
        if (mem != 0) { _vkFreeMemory(_vkDevice, mem, IntPtr.Zero); mem = 0; }
    }

    private void UploadVulkanMegaBuffersIfDirty()
    {
        if (!_geometryDirty || _cpuVertices.Count == 0 || _cpuIndices.Count == 0) return;
        _geometryDirty = false;
        _vkDeviceWaitIdle(_vkDevice);
        if (_vkVertexBuf != 0) { _vkDestroyBuffer(_vkDevice, _vkVertexBuf, IntPtr.Zero); _vkVertexBuf = 0; }
        if (_vkVertexMem != 0) { _vkFreeMemory(_vkDevice, _vkVertexMem, IntPtr.Zero); _vkVertexMem = 0; }
        if (_vkIndexBuf != 0) { _vkDestroyBuffer(_vkDevice, _vkIndexBuf, IntPtr.Zero); _vkIndexBuf = 0; }
        if (_vkIndexMem != 0) { _vkFreeMemory(_vkDevice, _vkIndexMem, IntPtr.Zero); _vkIndexMem = 0; }
        _vkUploadedVertBytes = _cpuVertices.Count * sizeof(Vertex3D);
        _vkUploadedIdxBytes = _cpuIndices.Count * sizeof(uint);
        CreateVulkanBuffer((ulong)_vkUploadedVertBytes, 0x80, 0x2 | 0x4, out _vkVertexBuf, out _vkVertexMem);
        CreateVulkanBuffer((ulong)_vkUploadedIdxBytes, 0x40, 0x2 | 0x4, out _vkIndexBuf, out _vkIndexMem);
        void* p;
        CheckVk(_vkMapMemory(_vkDevice, _vkVertexMem, 0, (ulong)_vkUploadedVertBytes, 0, out p), "MapVB");
        fixed (Vertex3D* s = CollectionsMarshal.AsSpan(_cpuVertices)) Buffer.MemoryCopy(s, p, _vkUploadedVertBytes, _vkUploadedVertBytes);
        _vkUnmapMemory(_vkDevice, _vkVertexMem);
        CheckVk(_vkMapMemory(_vkDevice, _vkIndexMem, 0, (ulong)_vkUploadedIdxBytes, 0, out p), "MapIB");
        fixed (uint* s = CollectionsMarshal.AsSpan(_cpuIndices)) Buffer.MemoryCopy(s, p, _vkUploadedIdxBytes, _vkUploadedIdxBytes);
        _vkUnmapMemory(_vkDevice, _vkIndexMem);
    }

    private void RenderAndPresentVulkan(in SwapchainNativeTarget target)
    {
        UploadVulkanMegaBuffersIfDirty();
        int slot = _vkFrameSlot;
        ulong fence = _vkFences[slot];
        CheckVk(_vkWaitForFences(_vkDevice, 1, &fence, 1, ulong.MaxValue), "WaitFence");
        CheckVk(_vkResetFences(_vkDevice, 1, &fence), "ResetFence");

        ulong postFb = GetOrCreateVulkanPostFramebuffer(target);
        IntPtr cmd = _vkCmdBuffers[slot];
        CheckVk(_vkResetCommandBuffer(cmd, 0), "ResetCmd");
        var bi = new VkCommandBufferBeginInfo { sType = 42, flags = 1 };
        CheckVk(_vkBeginCommandBuffer(cmd, &bi), "BeginCmd");

        var vpFlip = new VkViewport { x = 0, y = target.Height, width = target.Width, height = -target.Height, minDepth = 0f, maxDepth = 1f };
        var vpStd = new VkViewport { x = 0, y = 0, width = target.Width, height = target.Height, minDepth = 0f, maxDepth = 1f };
        var sc = new VkRect2D { extent = new VkExtent2D { width = (uint)target.Width, height = (uint)target.Height } };

        // Upload per-frame instances, shadow UBO & VFX buffers.
        ShadowLightConstants shConst = _shadowPush;
        Buffer.MemoryCopy(&shConst, (void*)_vkShadowUboMapped[slot], (nuint)sizeof(ShadowLightConstants), (nuint)sizeof(ShadowLightConstants));
        bool hasCityDraws = _frameInstanceCount > 0 && _frameDraws.Count > 0 && _vkVertexBuf != 0;
        if (hasCityDraws)
        {
            nuint copyBytes = checked((nuint)sizeof(MeshInstance3D) * (nuint)_frameInstanceCount);
            Buffer.MemoryCopy(_frameInstances, (void*)_vkInstanceMapped[slot], copyBytes, copyBytes);
        }
        if (_frameFlameCount > 0 || _frameHeatCount > 0)
        {
            VfxParticle3D* dst = (VfxParticle3D*)_vkVfxMapped[slot];
            if (_frameFlameCount > 0) Buffer.MemoryCopy(_frameFlames, dst, (nuint)(_frameFlameCount * sizeof(VfxParticle3D)), (nuint)(_frameFlameCount * sizeof(VfxParticle3D)));
            if (_frameHeatCount > 0) Buffer.MemoryCopy(_frameHeat, dst + _maxVfxParticles, (nuint)(_frameHeatCount * sizeof(VfxParticle3D)), (nuint)(_frameHeatCount * sizeof(VfxParticle3D)));
        }

        // --- PASS 0: 2048x2048 Directional Shadow Map ---
        VkClearValue cSh = new() { depth = 1f };
        var scSh = new VkRect2D { extent = new VkExtent2D { width = ShadowMapSize, height = ShadowMapSize } };
        var vpSh = new VkViewport { x = 0, y = ShadowMapSize, width = ShadowMapSize, height = -ShadowMapSize, minDepth = 0f, maxDepth = 1f };
        var rpSh = new VkRenderPassBeginInfo { sType = 43, renderPass = _vkRenderPassShadow, framebuffer = _vkFbShadow, renderArea = scSh, clearValueCount = 1, pClearValues = &cSh };
        _vkCmdBeginRenderPass(cmd, &rpSh, 0);
        if (hasCityDraws && _shadowPush.ShadowParams.W > 0.5f)
        {
            _vkCmdSetViewport(cmd, 0, 1, &vpSh);
            _vkCmdSetScissor(cmd, 0, 1, &scSh);
            _vkCmdBindPipeline(cmd, 0, _vkShadowPipeline);
            ulong dsC = _vkDescSets[slot]; _vkCmdBindDescriptorSets(cmd, 0, _vkPipelineLayout, 0, 1, &dsC, 0, null);
            ulong vb = _vkVertexBuf, vo = 0; _vkCmdBindVertexBuffers(cmd, 0, 1, &vb, &vo);
            _vkCmdBindIndexBuffer(cmd, _vkIndexBuf, 0, 1);
            CityDrawPushConstants spush = _framePush;
            spush.ViewProj = _shadowPush.LightViewProj;
            uint ps = (uint)sizeof(CityDrawPushConstants);
            for (int i = 0; i < _frameDraws.Count; i++)
            {
                DrawBucket d = _frameDraws[i];
                if ((d.ArchetypeId & 6) != 0) continue; // skip ocean & sky dome
                MeshRange r = _meshes[d.MeshId];
                spush.BaseInstance = d.StartInstance; spush.Flags = d.ArchetypeId;
                _vkCmdPushConstants(cmd, _vkPipelineLayout, 1 | 16, 0, ps, &spush);
                _vkCmdDrawIndexed(cmd, (uint)r.IndexCount, d.InstanceCount, (uint)r.IndexOffset, r.VertexOffset, 0);
            }
        }
        _vkCmdEndRenderPass(cmd);

        // --- PASS 1 + 2a: SceneColor + D32F ---
        VkClearValue* cScene = stackalloc VkClearValue[2];
        cScene[0] = new VkClearValue { r = _clearColor.R / 255f, g = _clearColor.G / 255f, b = _clearColor.B / 255f, a = 1f };
        cScene[1] = new VkClearValue { depth = 1f };
        var rpS = new VkRenderPassBeginInfo { sType = 43, renderPass = _vkRenderPassScene, framebuffer = _vkFbScene, renderArea = sc, clearValueCount = 2, pClearValues = cScene };
        _vkCmdBeginRenderPass(cmd, &rpS, 0);
        _vkCmdSetViewport(cmd, 0, 1, &vpFlip);
        _vkCmdSetScissor(cmd, 0, 1, &sc);

        if (hasCityDraws)
        {
            _vkCmdBindPipeline(cmd, 0, _vkPipeline);
            ulong dsC = _vkDescSets[slot]; _vkCmdBindDescriptorSets(cmd, 0, _vkPipelineLayout, 0, 1, &dsC, 0, null);
            ulong vb = _vkVertexBuf, vo = 0; _vkCmdBindVertexBuffers(cmd, 0, 1, &vb, &vo);
            _vkCmdBindIndexBuffer(cmd, _vkIndexBuf, 0, 1);
            CityDrawPushConstants push = _framePush;
            uint ps = (uint)sizeof(CityDrawPushConstants);
            for (int i = 0; i < _frameDraws.Count; i++)
            {
                DrawBucket d = _frameDraws[i]; MeshRange r = _meshes[d.MeshId];
                push.BaseInstance = d.StartInstance; push.Flags = d.ArchetypeId;
                _vkCmdPushConstants(cmd, _vkPipelineLayout, 1 | 16, 0, ps, &push);
                _vkCmdDrawIndexed(cmd, (uint)r.IndexCount, d.InstanceCount, (uint)r.IndexOffset, r.VertexOffset, 0);
            }
        }
        if (_frameFlameCount > 0)
        {
            _vkCmdBindPipeline(cmd, 0, _vkFlamePipeline);
            ulong dsV = _vkVfxDescSets[slot]; _vkCmdBindDescriptorSets(cmd, 0, _vkVfxPipelineLayout, 0, 1, &dsV, 0, null);
            VfxPushConstants vf = _vfxPush; vf.BaseParticle = 0;
            _vkCmdPushConstants(cmd, _vkVfxPipelineLayout, 1 | 16, 0, (uint)sizeof(VfxPushConstants), &vf);
            _vkCmdDraw(cmd, 6, (uint)_frameFlameCount, 0, 0);
        }
        _vkCmdEndRenderPass(cmd);

        // --- PASS 2b: HeatMask ---
        VkClearValue cHeat = new() { r = 0.5f, g = 0.5f, b = 0f, a = 0f };
        var rpH = new VkRenderPassBeginInfo { sType = 43, renderPass = _vkRenderPassHeat, framebuffer = _vkFbHeat, renderArea = sc, clearValueCount = 1, pClearValues = &cHeat };
        _vkCmdBeginRenderPass(cmd, &rpH, 0);
        if (_frameHeatCount > 0)
        {
            _vkCmdSetViewport(cmd, 0, 1, &vpFlip);
            _vkCmdSetScissor(cmd, 0, 1, &sc);
            _vkCmdBindPipeline(cmd, 0, _vkHeatPipeline);
            ulong dsV = _vkVfxDescSets[slot]; _vkCmdBindDescriptorSets(cmd, 0, _vkVfxPipelineLayout, 0, 1, &dsV, 0, null);
            VfxPushConstants vh = _vfxPush; vh.BaseParticle = (uint)_maxVfxParticles;
            _vkCmdPushConstants(cmd, _vkVfxPipelineLayout, 1 | 16, 0, (uint)sizeof(VfxPushConstants), &vh);
            _vkCmdDraw(cmd, 6, (uint)_frameHeatCount, 0, 0);
        }
        _vkCmdEndRenderPass(cmd);

        // --- PASS 3: Post-heat composite -> Swapchain ---
        var rpP = new VkRenderPassBeginInfo { sType = 43, renderPass = _vkRenderPassPost, framebuffer = postFb, renderArea = sc };
        _vkCmdBeginRenderPass(cmd, &rpP, 0);
        _vkCmdSetViewport(cmd, 0, 1, &vpStd);
        _vkCmdSetScissor(cmd, 0, 1, &sc);
        _vkCmdBindPipeline(cmd, 0, _vkPostPipeline);
        ulong dsP = _vkPostDescSet; _vkCmdBindDescriptorSets(cmd, 0, _vkPostPipelineLayout, 0, 1, &dsP, 0, null);
        PostHeatPushConstants pc = _postPush;
        _vkCmdPushConstants(cmd, _vkPostPipelineLayout, 16, 0, (uint)sizeof(PostHeatPushConstants), &pc);
        _vkCmdDraw(cmd, 3, 1, 0, 0);
        _vkCmdEndRenderPass(cmd);

        CheckVk(_vkEndCommandBuffer(cmd), "EndCmd");
        ulong waitSem = (ulong)target.WaitSemaphore, sigSem = (ulong)target.SignalSemaphore;
        uint waitStage = 0x400;
        var submit = new VkSubmitInfo { sType = 4, waitSemaphoreCount = waitSem != 0 ? 1u : 0u, pWaitSemaphores = waitSem != 0 ? &waitSem : null, pWaitDstStageMask = waitSem != 0 ? &waitStage : null, commandBufferCount = 1, pCommandBuffers = &cmd, signalSemaphoreCount = sigSem != 0 ? 1u : 0u, pSignalSemaphores = sigSem != 0 ? &sigSem : null };
        CheckVk(_vkQueueSubmit(_vkQueue, 1, &submit, fence), "QueueSubmit");
        _vkFrameSlot = (slot + 1) % VkFramesInFlight;
    }

    private ulong GetOrCreateVulkanPostFramebuffer(in SwapchainNativeTarget target)
    {
        if (_vkPostFramebuffers.TryGetValue(target.ViewOrLayoutHandle, out ulong fb)) return fb;
        ulong att = (ulong)target.ViewOrLayoutHandle;
        var ci = new VkFramebufferCreateInfo { sType = 37, renderPass = _vkRenderPassPost, attachmentCount = 1, pAttachments = &att, width = (uint)target.Width, height = (uint)target.Height, layers = 1 };
        CheckVk(_vkCreateFramebuffer(_vkDevice, &ci, IntPtr.Zero, out fb), "CreatePostFb");
        _vkPostFramebuffers[target.ViewOrLayoutHandle] = fb;
        return fb;
    }

    private void DestroyVulkanPostFramebuffers()
    {
        foreach (ulong fb in _vkPostFramebuffers.Values) _vkDestroyFramebuffer(_vkDevice, fb, IntPtr.Zero);
        _vkPostFramebuffers.Clear();
    }

    private ulong CreateShaderModule(byte[] spv)
    {
        fixed (byte* p = spv) { var ci = new VkShaderModuleCreateInfo { sType = 16, codeSize = (nuint)spv.Length, pCode = (IntPtr)p }; CheckVk(_vkCreateShaderModule(_vkDevice, &ci, IntPtr.Zero, out ulong m), "CreateShader"); return m; }
    }

    private void CreateVulkanBuffer(ulong size, uint usage, uint memProps, out ulong buf, out ulong mem)
    {
        var ci = new VkBufferCreateInfo { sType = 12, size = size, usage = usage };
        CheckVk(_vkCreateBuffer(_vkDevice, &ci, IntPtr.Zero, out buf), "CreateBuf");
        _vkGetBufferMemoryRequirements(_vkDevice, buf, out VkMemoryRequirements req);
        var ai = new VkMemoryAllocateInfo { sType = 5, allocationSize = req.size, memoryTypeIndex = FindMemoryType(req.memoryTypeBits, memProps) };
        CheckVk(_vkAllocateMemory(_vkDevice, &ai, IntPtr.Zero, out mem), "AllocBuf");
        CheckVk(_vkBindBufferMemory(_vkDevice, buf, mem, 0), "BindBuf");
    }

    private uint FindMemoryType(uint filter, uint flags)
    {
        VkPhysicalDeviceMemoryProperties props; _vkGetPhysicalDeviceMemoryProperties(_vkPhysDevice, &props);
        VkMemoryType* mts = &props.mt0;
        for (uint i = 0; i < props.memoryTypeCount; i++)
            if ((filter & (1u << (int)i)) != 0 && (mts[i].propertyFlags & flags) == flags) return i;
        throw new InvalidOperationException($"No Vulkan memory type matched filter=0x{filter:X} flags=0x{flags:X}.");
    }

    private IntPtr GetVkProc(string name)
    {
        byte[] utf8 = Encoding.ASCII.GetBytes(name + "\0");
        fixed (byte* p = utf8) { IntPtr fn = _vkGetDeviceProcAddr(_vkDevice, p); if (fn == IntPtr.Zero) throw new EntryPointNotFoundException($"Missing Vulkan export '{name}'."); return fn; }
    }

    private static void CheckVk(int res, string site) { if (res != 0) throw new InvalidOperationException($"Vulkan {site} failed: VkResult={res}."); }

    private void DisposeVulkan()
    {
        if (_vkDevice == IntPtr.Zero) return;
        try { if (_vkDeviceWaitIdle != null) _vkDeviceWaitIdle(_vkDevice); } catch { }
        DestroyVulkanPostFramebuffers();
        if (_vkFbShadow != 0) _vkDestroyFramebuffer(_vkDevice, _vkFbShadow, IntPtr.Zero);
        if (_vkFbScene != 0) _vkDestroyFramebuffer(_vkDevice, _vkFbScene, IntPtr.Zero);
        if (_vkFbHeat != 0) _vkDestroyFramebuffer(_vkDevice, _vkFbHeat, IntPtr.Zero);
        DestroyImage(ref _vkDepthImage, ref _vkDepthMem, ref _vkDepthView);
        DestroyImage(ref _vkShadowImage, ref _vkShadowMem, ref _vkShadowView);
        DestroyImage(ref _vkSceneImage, ref _vkSceneMem, ref _vkSceneView);
        DestroyImage(ref _vkHeatImage, ref _vkHeatMem, ref _vkHeatView);
        if (_vkVertexBuf != 0) _vkDestroyBuffer(_vkDevice, _vkVertexBuf, IntPtr.Zero);
        if (_vkVertexMem != 0) _vkFreeMemory(_vkDevice, _vkVertexMem, IntPtr.Zero);
        if (_vkIndexBuf != 0) _vkDestroyBuffer(_vkDevice, _vkIndexBuf, IntPtr.Zero);
        if (_vkIndexMem != 0) _vkFreeMemory(_vkDevice, _vkIndexMem, IntPtr.Zero);
        for (int i = 0; i < _vkInstanceBuffers.Length; i++)
        {
            if (_vkInstanceMemories[i] != 0) _vkUnmapMemory(_vkDevice, _vkInstanceMemories[i]);
            if (_vkInstanceBuffers[i] != 0) _vkDestroyBuffer(_vkDevice, _vkInstanceBuffers[i], IntPtr.Zero);
            if (_vkInstanceMemories[i] != 0) _vkFreeMemory(_vkDevice, _vkInstanceMemories[i], IntPtr.Zero);
            if (_vkShadowUboMemories[i] != 0) _vkUnmapMemory(_vkDevice, _vkShadowUboMemories[i]);
            if (_vkShadowUboBuffers[i] != 0) _vkDestroyBuffer(_vkDevice, _vkShadowUboBuffers[i], IntPtr.Zero);
            if (_vkShadowUboMemories[i] != 0) _vkFreeMemory(_vkDevice, _vkShadowUboMemories[i], IntPtr.Zero);
            if (_vkVfxMemories[i] != 0) _vkUnmapMemory(_vkDevice, _vkVfxMemories[i]);
            if (_vkVfxBuffers[i] != 0) _vkDestroyBuffer(_vkDevice, _vkVfxBuffers[i], IntPtr.Zero);
            if (_vkVfxMemories[i] != 0) _vkFreeMemory(_vkDevice, _vkVfxMemories[i], IntPtr.Zero);
            if (_vkFences[i] != 0) _vkDestroyFence(_vkDevice, _vkFences[i], IntPtr.Zero);
        }
        if (_vkSampler != 0) _vkDestroySampler(_vkDevice, _vkSampler, IntPtr.Zero);
        if (_vkCmdPool != 0) _vkDestroyCommandPool(_vkDevice, _vkCmdPool, IntPtr.Zero);
        if (_vkDescPool != 0) _vkDestroyDescriptorPool(_vkDevice, _vkDescPool, IntPtr.Zero);
        if (_vkPostPipeline != 0) _vkDestroyPipeline(_vkDevice, _vkPostPipeline, IntPtr.Zero);
        if (_vkHeatPipeline != 0) _vkDestroyPipeline(_vkDevice, _vkHeatPipeline, IntPtr.Zero);
        if (_vkFlamePipeline != 0) _vkDestroyPipeline(_vkDevice, _vkFlamePipeline, IntPtr.Zero);
        if (_vkShadowPipeline != 0) _vkDestroyPipeline(_vkDevice, _vkShadowPipeline, IntPtr.Zero);
        if (_vkPipeline != 0) _vkDestroyPipeline(_vkDevice, _vkPipeline, IntPtr.Zero);
        if (_vkPostPipelineLayout != 0) _vkDestroyPipelineLayout(_vkDevice, _vkPostPipelineLayout, IntPtr.Zero);
        if (_vkVfxPipelineLayout != 0) _vkDestroyPipelineLayout(_vkDevice, _vkVfxPipelineLayout, IntPtr.Zero);
        if (_vkPipelineLayout != 0) _vkDestroyPipelineLayout(_vkDevice, _vkPipelineLayout, IntPtr.Zero);
        if (_vkRenderPassPost != 0) _vkDestroyRenderPass(_vkDevice, _vkRenderPassPost, IntPtr.Zero);
        if (_vkRenderPassHeat != 0) _vkDestroyRenderPass(_vkDevice, _vkRenderPassHeat, IntPtr.Zero);
        if (_vkRenderPassScene != 0) _vkDestroyRenderPass(_vkDevice, _vkRenderPassScene, IntPtr.Zero);
        if (_vkRenderPassShadow != 0) _vkDestroyRenderPass(_vkDevice, _vkRenderPassShadow, IntPtr.Zero);
        if (_vkPostDescSetLayout != 0) _vkDestroyDescriptorSetLayout(_vkDevice, _vkPostDescSetLayout, IntPtr.Zero);
        if (_vkVfxDescSetLayout != 0) _vkDestroyDescriptorSetLayout(_vkDevice, _vkVfxDescSetLayout, IntPtr.Zero);
        if (_vkDescSetLayout != 0) _vkDestroyDescriptorSetLayout(_vkDevice, _vkDescSetLayout, IntPtr.Zero);
        if (_vkLib != IntPtr.Zero) { NativeLibrary.Free(_vkLib); _vkLib = IntPtr.Zero; }
    }
}
